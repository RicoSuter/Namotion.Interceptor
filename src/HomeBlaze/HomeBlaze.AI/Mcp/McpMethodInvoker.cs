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
/// confirmation or user interface it requires, the access policy and the methods that no client may call, converts the
/// arguments, invokes the method and turns the outcome into the tool result. invoke_query, invoke_operation and the
/// Markdown tools share it, so its refusals apply to every client, agents and external clients alike.
/// </summary>
internal sealed class McpMethodInvoker
{
    private readonly Func<IInterceptorSubject> _rootSubjectProvider;
    private readonly McpServerConfiguration _configuration;
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger _logger;
    private readonly bool _isReadOnly;

    /// <param name="rootSubjectProvider">Resolves the root subject when a tool runs.</param>
    /// <param name="configuration">
    /// The configuration of the tools, whose access policy decides which subjects and methods are readable and which
    /// methods may be invoked.
    /// </param>
    /// <param name="serviceProvider">Resolves the services that the methods take.</param>
    /// <param name="logger">Logs failed calls.</param>
    /// <param name="isReadOnly">Whether operations are blocked.</param>
    public McpMethodInvoker(
        Func<IInterceptorSubject> rootSubjectProvider,
        McpServerConfiguration configuration,
        IServiceProvider serviceProvider,
        ILogger logger,
        bool isReadOnly)
    {
        _rootSubjectProvider = rootSubjectProvider;
        _configuration = configuration;
        _serviceProvider = serviceProvider;
        _logger = logger;
        _isReadOnly = isReadOnly;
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

    /// <summary>
    /// Invokes the method and returns <c>{ success, result }</c>, or <c>{ error }</c> when the call is refused, an argument
    /// does not fit or the method fails. A method the access policy does not allow to read is not found; one it does not
    /// allow to execute is refused. The methods whose result or change the policy cannot decide are refused to every client,
    /// whatever the policy allows: SetMetadata, SetOrder, SearchMetadata, GetOrder and ReadEvaluatedContent.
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

        // A refusal of the call is reported before an argument that does not fit.
        var inputParameters = method.Parameters.Where(parameter => parameter.RequiresInput).ToArray();
        var (arguments, argumentError) = ReadArguments(argumentsElement, inputParameters);
        var callError = GetCallError(subject, methodProperty, methodName, method) ?? argumentError;
        if (callError is not null)
        {
            return new { error = callError };
        }

        try
        {
            var result = MethodResultLimit.Apply(await method.InvokeAsync(arguments, _serviceProvider, cancellationToken));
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
            _configuration.AccessPolicy.IsAllowed(property, McpAccessActions.Read)
                ? (property, method)
                : null;
    }

    // A method that requires confirmation or a user interface is refused whatever the access policy allows: the system
    // rules of the HomeBlaze policy deny executing it, and a configuration without that policy, such as
    // AllowAllMcpAccessPolicy, is refused here as well. Checked first, so that the client is told the actual reason.
    private string? GetCallError(RegisteredSubject subject, RegisteredSubjectProperty methodProperty, string methodName, MethodMetadata method)
    {
        if (method.RequiresConfirmation)
        {
            return $"'{methodName}' requires confirmation by a person and cannot be called through MCP; run it from the HomeBlaze UI.";
        }

        if (method.RequiresUserInterface)
        {
            return $"'{methodName}' can only be completed by a person in the HomeBlaze UI and cannot be called through MCP.";
        }

        if (!_configuration.AccessPolicy.IsAllowed(methodProperty, AuthorizationActions.Execute.Name))
        {
            return GetNotPermittedMessage(methodName, method.Kind);
        }

        if (GetUnavailableMessage(methodProperty.Name) is { } unavailable)
        {
            return unavailable;
        }

        if (IsPageRewriteRefused(subject, methodProperty))
        {
            return "This page is not editable. The access policy does not allow it.";
        }

        return null;
    }

    // Rewriting a page also needs edit on its content. Moves into the operations once they can ask their caller.
    private bool IsPageRewriteRefused(RegisteredSubject subject, RegisteredSubjectProperty methodProperty) =>
        IsPageRewrite(subject, methodProperty) &&
        (subject.TryGetProperty(nameof(MarkdownFile.Content)) is not { } content ||
         !_configuration.AccessPolicy.IsAllowed(content, AuthorizationActions.Edit.Name));

    private static bool IsPageRewrite(RegisteredSubject subject, RegisteredSubjectProperty methodProperty) =>
        subject.Subject is MarkdownFile &&
        methodProperty.Name is HomeBlazeMarkdownToolProvider.ReplaceContentMethodName or HomeBlazeMarkdownToolProvider.ReplaceTextMethodName;

    // Refused by name on every subject, as the policy decides about members and not about what these methods read or
    // write: the metadata of other subjects, the names of hidden children and the values that a page expression reads.
    private static string? GetUnavailableMessage(string methodName) => methodName switch
    {
        "SetMetadata" or "SetOrder" =>
            $"'{methodName}' cannot be called through MCP: metadata and the order of children are changed in the HomeBlaze UI.",
        "SearchMetadata" or "GetOrder" =>
            $"'{methodName}' cannot be called through MCP; read the metadata of a subject with get_property.",
        "ReadEvaluatedContent" =>
            $"'{methodName}' cannot be called through MCP; read the page with ReadRawContent and its values with get_property.",
        _ => null
    };

    /// <summary>The refusal of a method the access policy does not allow to execute.</summary>
    private static string GetNotPermittedMessage(string methodName, MethodKind kind) =>
        $"{(kind == MethodKind.Query ? "Query" : "Operation")} '{methodName}' is not permitted. The access policy does not allow it.";

    /// <summary>
    /// Gets the methods of the subject that the tools offer, see <see cref="ToolMethods.Get"/>, and that the access policy
    /// of the configuration allows to read, ordered by position.
    /// </summary>
    public IEnumerable<MethodMetadata> GetReadableMethods(RegisteredSubject subject) =>
        ToolMethods.Get(subject).Where(method =>
            subject.TryGetProperty(method.PropertyName) is { } property && _configuration.AccessPolicy.IsAllowed(property, McpAccessActions.Read));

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
