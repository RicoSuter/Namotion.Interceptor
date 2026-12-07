using System.Text.Json;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Metadata;
using HomeBlaze.Authorization;
using HomeBlaze.Services;
using HomeBlaze.Storage.Files;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor;
using Namotion.Interceptor.Mcp;
using Namotion.Interceptor.Mcp.Abstractions;
using Namotion.Interceptor.Mcp.Tools;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.AI.Mcp;

/// <summary>
/// Resolves the subject of an MCP tool and calls a query or operation method of it: checks the method kind, the
/// confirmation or user interface it requires, the access policy and the operation filter, converts the arguments, invokes the
/// method and turns the outcome into the tool result. invoke_query, invoke_operation and the Markdown tools share it, so it
/// is where the read check of page expressions is set for the queries of every client, agents and external clients alike.
/// </summary>
internal sealed class McpMethodInvoker
{
    private readonly Func<IInterceptorSubject> _rootSubjectProvider;
    private readonly McpServerConfiguration _configuration;
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger _logger;
    private readonly bool _isReadOnly;
    private readonly Func<RegisteredSubject, MethodMetadata, object?[], string?>? _operationFilter;
    private readonly Func<RegisteredSubject, MethodMetadata, object?[], object?, object?>? _resultFilter;
    private readonly McpPageReadAccess? _pageReadAccess;

    /// <param name="rootSubjectProvider">Resolves the root subject when a tool runs.</param>
    /// <param name="configuration">
    /// The configuration of the tools, whose access policy decides which subjects and methods are readable and which
    /// methods may be invoked.
    /// </param>
    /// <param name="serviceProvider">Resolves the services that the methods take.</param>
    /// <param name="logger">Logs failed calls.</param>
    /// <param name="isReadOnly">Whether operations are blocked.</param>
    /// <param name="operationFilter">Gets why a call of an operation with the given arguments is refused, or null when it is not.</param>
    /// <param name="resultFilter">Gets the result that the caller is given in place of the result of a method called with
    /// the given input arguments; null passes every result on.</param>
    public McpMethodInvoker(
        Func<IInterceptorSubject> rootSubjectProvider,
        McpServerConfiguration configuration,
        IServiceProvider serviceProvider,
        ILogger logger,
        bool isReadOnly,
        Func<RegisteredSubject, MethodMetadata, object?[], string?>? operationFilter,
        Func<RegisteredSubject, MethodMetadata, object?[], object?, object?>? resultFilter = null)
    {
        _rootSubjectProvider = rootSubjectProvider;
        _configuration = configuration;
        _serviceProvider = serviceProvider;
        _logger = logger;
        _isReadOnly = isReadOnly;
        _operationFilter = operationFilter;
        _resultFilter = resultFilter;
        _pageReadAccess = McpPageReadAccess.TryCreate(configuration);
    }

    /// <summary>
    /// Resolves the subject whose path is the string argument <paramref name="pathArgument"/> of the tool input: the root
    /// for an empty path or "/". A subject the access policy hides is not found.
    /// </summary>
    /// <param name="input">The tool input.</param>
    /// <param name="pathArgument">The name of the argument that holds the path.</param>
    /// <param name="path">The path, or empty when the argument is missing.</param>
    /// <param name="error">The result for the client when null is returned: the argument is missing or not a string, or no subject is at the path.</param>
    public RegisteredSubject? TryResolveSubject(JsonElement input, string pathArgument, out string path, out object? error)
    {
        if (!input.TryGetProperty(pathArgument, out var pathElement))
        {
            path = string.Empty;
            error = new { error = $"Missing parameter '{pathArgument}'." };
            return null;
        }

        if (pathElement.ValueKind != JsonValueKind.String)
        {
            path = string.Empty;
            error = new { error = $"Parameter '{pathArgument}' must be a string." };
            return null;
        }

        path = pathElement.GetString()!;
        var subject = _rootSubjectProvider().TryGetRegisteredSubject();
        if (subject is not null && !string.IsNullOrEmpty(path) && path != "/")
        {
            subject = _configuration.TryGetReadableSubject(subject, path);
        }

        error = subject is null ? new { error = "Subject not found." } : null;
        return subject;
    }

    // Only a query evaluates pages for the caller. An operation changes state, and the change handlers, renders and
    // background work it starts must not inherit the caller's check. Entered without one as well, so that a check of the
    // flow the tool is called on never carries over. A page rewrite gets only the subject check, for the references of
    // its layout blocks, and clears it before its write.
    private async Task<object?> InvokeWithReadAccessAsync(
        RegisteredSubject subject, RegisteredSubjectProperty methodProperty, MethodMetadata method, object?[]? arguments, CancellationToken cancellationToken)
    {
        var isQuery = method.Kind == MethodKind.Query;
        var readCheck = isQuery ? _pageReadAccess?.CreateCheck(_rootSubjectProvider()) : null;
        var subjectCheck = IsPageRewrite(subject, methodProperty) ? CreateSubjectCheck() : null;
        using (PropertyReadAccess.Enter(
            readCheck, isQuery && _configuration.ValueTransformations.Count > 0 ? _configuration.ApplyValueTransformations : null, subjectCheck))
        {
            return await method.InvokeAsync(arguments, _serviceProvider, cancellationToken);
        }
    }

    // A path leads to a subject the caller may read when the tools resolve it to that subject, so that a layout
    // reference cannot tell whether a hidden subject exists. Null without an access policy, which reads every subject.
    private Func<string, IInterceptorSubject, bool>? CreateSubjectCheck()
    {
        if (_configuration.AccessPolicy is null)
        {
            return null;
        }

        var root = _rootSubjectProvider().TryGetRegisteredSubject();
        return (path, subject) => root is not null &&
            (path == "/"
                ? ReferenceEquals(root.Subject, subject)
                : ReferenceEquals(_configuration.TryGetReadableSubject(root, path)?.Subject, subject));
    }

    /// <summary>
    /// Invokes the method and returns <c>{ success, result }</c>, or <c>{ error }</c> when the call is refused, an argument
    /// does not fit or the method fails. A method the access policy does not allow to read is not found; one it does not
    /// allow to execute is refused. A query runs with the policy's read check and the value transformations of the
    /// configuration as <see cref="PropertyReadAccess"/>, so a page expression over a property that does not resolve
    /// through the readable resolution of the tools, because it or a property on its path is not readable or a subject on
    /// its path is hidden, renders empty, and one over a readable property renders the value the tools return. An
    /// operation runs without either; a Markdown page rewrite runs with the policy's subject check as
    /// <see cref="PropertyReadAccess"/>, so a layout reference to a subject the tools do not resolve is refused as if
    /// no subject were there.
    /// </summary>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled during the call.</exception>
    /// <param name="subject">The subject that has the method.</param>
    /// <param name="methodName">The registered method name.</param>
    /// <param name="allowedKind">The kind of method the calling tool may invoke.</param>
    /// <param name="argumentsElement">The arguments object by parameter name; undefined or null when none are given.</param>
    /// <param name="cancellationToken">Passed to the method.</param>
    public async Task<object?> InvokeAsync(
        RegisteredSubject subject, string methodName, MethodKind allowedKind, JsonElement argumentsElement, CancellationToken cancellationToken)
    {
        if (TryGetReadableMethod(subject, methodName) is not var (methodProperty, method))
        {
            return new { error = $"Method not found: {methodName}" };
        }

        if (method.Kind != allowedKind)
        {
            return new { error = DescribeWrongKind(methodName, method.Kind) };
        }

        // Read before the refusals are checked, as an operation can be refused for what it is called on, such as an
        // agent that a path names, and reported only after them.
        var inputParameters = method.Parameters.Where(parameter => parameter.RequiresInput).ToArray();
        var (arguments, argumentError) = ReadArguments(argumentsElement, inputParameters);
        var callError = GetCallError(subject, methodProperty, methodName, method, arguments ?? []) ?? argumentError;
        if (callError is not null)
        {
            return new { error = callError };
        }

        try
        {
            var result = await InvokeWithReadAccessAsync(subject, methodProperty, method, arguments, cancellationToken);
            result = MethodResultLimit.Apply(_resultFilter is null ? result : _resultFilter(subject, method, arguments ?? [], result));
            return result is not null ? new { success = true, result } : new { success = true };
        }
        catch (ArgumentException exception)
        {
            // Argument validation messages are written for the caller, for example listing the known values.
            _logger.LogWarning(exception, "Method '{MethodName}' rejected an argument.", methodName);
            return new { error = exception.Message };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Failed to invoke method '{MethodName}' on subject.", methodName);
            return new { error = "Method invocation failed. Check server logs for details." };
        }
    }

    // A method hidden by the access policy is reported as not found, not as hidden.
    private (RegisteredSubjectProperty Property, MethodMetadata Method)? TryGetReadableMethod(RegisteredSubject subject, string methodName)
    {
        var property = subject.TryGetProperty(methodName);
        return property?.TryGetMethodMetadata() is { } method &&
            _configuration.IsAllowed(property, McpAccessActions.Read)
                ? (property, method)
                : null;
    }

    // A method that requires confirmation or a user interface is refused whatever the access policy allows: the system
    // rules of the HomeBlaze policy deny executing it, and a configuration without that policy, such as
    // AllowAllMcpAccessPolicy, is refused here as well. Checked first, so that the client is told the actual reason.
    // The arguments are empty when they could not be read.
    private string? GetCallError(
        RegisteredSubject subject, RegisteredSubjectProperty methodProperty, string methodName, MethodMetadata method, object?[] arguments)
    {
        if (method.RequiresConfirmation)
        {
            return $"'{methodName}' requires confirmation by a person and cannot be called through MCP; run it from the HomeBlaze UI.";
        }

        if (method.RequiresUserInterface)
        {
            return $"'{methodName}' can only be completed by a person in the HomeBlaze UI and cannot be called through MCP.";
        }

        if (!_configuration.IsAllowed(methodProperty, AuthorizationActions.Execute.Name))
        {
            return GetNotPermittedMessage(methodName, method.Kind);
        }

        if (IsPageRewriteRefused(subject, methodProperty))
        {
            return "This page is not editable. The access policy does not allow it.";
        }

        if (method.Kind == MethodKind.Operation && _operationFilter?.Invoke(subject, method, arguments) is { } filterError)
        {
            return filterError;
        }

        return null;
    }

    // Rewriting a page also needs edit on its content. Moves into the operations once they can ask their caller.
    private bool IsPageRewriteRefused(RegisteredSubject subject, RegisteredSubjectProperty methodProperty) =>
        IsPageRewrite(subject, methodProperty) &&
        (subject.TryGetProperty(nameof(MarkdownFile.Content)) is not { } content ||
         !_configuration.IsAllowed(content, AuthorizationActions.Edit.Name));

    private static bool IsPageRewrite(RegisteredSubject subject, RegisteredSubjectProperty methodProperty) =>
        subject.Subject is MarkdownFile &&
        methodProperty.Name is HomeBlazeMarkdownToolProvider.ReplaceContentMethodName or HomeBlazeMarkdownToolProvider.ReplaceTextMethodName;

    /// <summary>The refusal of a method the access policy does not allow to execute.</summary>
    private static string GetNotPermittedMessage(string methodName, MethodKind kind) =>
        $"{(kind == MethodKind.Query ? "Query" : "Operation")} '{methodName}' is not permitted. The access policy does not allow it.";

    /// <summary>
    /// Gets the methods of the subject that the tools offer, see <see cref="ToolMethods.Get"/>, and that the access policy
    /// of the configuration allows to read, ordered by position.
    /// </summary>
    public IEnumerable<MethodMetadata> GetReadableMethods(RegisteredSubject subject)
    {
        var methods = ToolMethods.Get(subject);
        return _configuration.AccessPolicy is not { } accessPolicy
            ? methods
            : methods.Where(method =>
                subject.TryGetProperty(method.PropertyName) is { } property && accessPolicy.IsAllowed(property, McpAccessActions.Read));
    }

    private string DescribeWrongKind(string methodName, MethodKind kind) => kind switch
    {
        MethodKind.Query => $"'{methodName}' is a query; call it with {HomeBlazeMcpToolProvider.InvokeQueryToolName}.",
        _ when _isReadOnly => $"'{methodName}' is an operation; it can only be called with {HomeBlazeMcpToolProvider.InvokeOperationToolName}, which is not available in read-only mode.",
        _ => $"'{methodName}' is an operation; call it with {HomeBlazeMcpToolProvider.InvokeOperationToolName}."
    };

    private static (object?[]? Arguments, string? Error) ReadArguments(JsonElement argumentsElement, MethodParameter[] inputParameters)
    {
        var argumentsError = GetArgumentsError(argumentsElement, inputParameters);
        if (argumentsError is not null)
        {
            return (null, argumentsError);
        }

        var hasArguments = argumentsElement.ValueKind == JsonValueKind.Object;

        var arguments = new object?[inputParameters.Length];
        for (var i = 0; i < inputParameters.Length; i++)
        {
            var parameter = inputParameters[i];
            if (!hasArguments || !argumentsElement.TryGetProperty(parameter.Name, out var argumentValue))
            {
                // A missing non-nullable argument would otherwise reach the method as default, for example a volume of 0.
                if (!parameter.IsNullable)
                {
                    return (null, $"Missing parameter '{parameter.Name}'. {DescribeExpectedParameters(inputParameters)}");
                }

                continue;
            }

            try
            {
                arguments[i] = McpValueConverter.Deserialize(argumentValue, parameter.Type);
            }
            catch (JsonException exception)
            {
                return (null, $"Invalid value for parameter '{parameter.Name}': {exception.Message}");
            }
        }

        return (arguments, null);
    }

    // No arguments, given as undefined or null, are valid; an object may only name input parameters.
    private static string? GetArgumentsError(JsonElement argumentsElement, MethodParameter[] inputParameters)
    {
        if (argumentsElement.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
        {
            return null;
        }

        if (argumentsElement.ValueKind != JsonValueKind.Object)
        {
            return $"'parameters' must be an object. {DescribeExpectedParameters(inputParameters)}";
        }

        foreach (var argument in argumentsElement.EnumerateObject())
        {
            if (!inputParameters.Any(parameter => parameter.Name == argument.Name))
            {
                return $"Unknown parameter '{argument.Name}'. {DescribeExpectedParameters(inputParameters)}";
            }
        }

        return null;
    }

    private static string DescribeExpectedParameters(MethodParameter[] inputParameters) =>
        inputParameters.Length == 0
            ? "The method takes no parameters."
            : $"Expected parameters: {string.Join(", ", inputParameters.Select(parameter => parameter.Name))}.";
}
