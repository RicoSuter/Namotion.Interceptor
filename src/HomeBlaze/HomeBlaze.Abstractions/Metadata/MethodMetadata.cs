using System.Reflection;
using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor;

namespace HomeBlaze.Abstractions.Metadata;

/// <summary>
/// Registry property value for methods exposed as dynamic properties.
/// Contains metadata and invocation capability, bound to a specific subject instance.
/// </summary>
public class MethodMetadata
{
    private readonly Func<object?[]?, object?> _invoke;

    /// <param name="invoke">
    /// A delegate that invokes the method with the fully resolved parameter array.
    /// May return a <see cref="Task"/> or <see cref="Task{T}"/>; the result is awaited
    /// and unwrapped automatically by <see cref="InvokeAsync"/>.
    /// </param>
    public MethodMetadata(Func<object?[]?, object?> invoke)
    {
        _invoke = invoke;
    }

    /// <summary>
    /// Creates a <see cref="MethodMetadata"/> that invokes a reflected method on the bound subject.
    /// </summary>
    public MethodMetadata(IInterceptorSubject subject, MethodInfo method)
        : this(arguments =>
        {
            try
            {
                return method.Invoke(subject, arguments);
            }
            catch (TargetInvocationException exception) when (exception.InnerException != null)
            {
                throw exception.InnerException;
            }
        })
    {
    }

    /// <summary>
    /// Whether this is an <see cref="MethodKind.Operation"/> or <see cref="MethodKind.Query"/>.
    /// </summary>
    public MethodKind Kind { get; init; }

    /// <summary>
    /// The display title shown in the UI.
    /// </summary>
    public string Title { get; init; } = string.Empty;

    /// <summary>
    /// An optional longer description of what the method does.
    /// </summary>
    public string? Description { get; init; }

    /// <summary>
    /// The name of the registry property this metadata is registered under.
    /// </summary>
    public string PropertyName { get; init; } = string.Empty;

    /// <summary>
    /// An optional icon identifier for UI rendering.
    /// </summary>
    public string? Icon { get; init; }

    /// <summary>
    /// Display order position (lower values appear first).
    /// </summary>
    public int Position { get; init; }

    /// <summary>
    /// The category the UI groups the method under, or null when it has none.
    /// </summary>
    public string? Category { get; init; }

    /// <summary>
    /// Whether the UI should show a confirmation dialog before invoking this method; see
    /// <see cref="Attributes.OperationAttribute.RequiresConfirmation"/>.
    /// </summary>
    public bool RequiresConfirmation { get; init; }

    /// <summary>
    /// Whether the method requires the <c>administer</c> action instead of <c>execute</c>; see
    /// <see cref="Attributes.OperationAttribute.RequiresAdministration"/>.
    /// </summary>
    public bool RequiresAdministration { get; init; }

    /// <summary>
    /// Whether only a person at a user interface can complete this method; see
    /// <see cref="Attributes.OperationAttribute.RequiresUserInterface"/>.
    /// </summary>
    public bool RequiresUserInterface { get; init; }

    /// <summary>
    /// Whether the method returns data of other subjects that is not filtered by the roles of the caller; see
    /// <see cref="Attributes.QueryAttribute.IsUnfiltered"/>.
    /// </summary>
    public bool IsUnfiltered { get; init; }

    /// <summary>
    /// What the operation is for, see <see cref="OperationPurpose"/>; <see cref="OperationPurpose.None"/> for a query and
    /// instead of <see cref="OperationPurpose.Delete"/> for an operation with a parameter that requires input.
    /// </summary>
    public OperationPurpose Purpose { get; init; }

    /// <summary>
    /// Whether user interfaces list the method, such as with an operation button or in a picker; false when the method,
    /// a method it overrides or an interface method it implements is marked <c>[Browsable(false)]</c>. A method that is
    /// not browsable is still part of the subject's API and is called by its path. True by default.
    /// </summary>
    public bool IsBrowsable { get; init; } = true;

    /// <summary>
    /// The method's parameter descriptors.
    /// </summary>
    public MethodParameter[] Parameters { get; init; } = [];

    /// <summary>
    /// The unwrapped return type (null for void/Task methods).
    /// For <c>Task&lt;T&gt;</c> return types this is <c>T</c>.
    /// </summary>
    public Type? ResultType { get; init; }

    /// <summary>
    /// Gets the name of the registry property a method is registered under: its name without an <c>Async</c> suffix.
    /// </summary>
    /// <param name="methodName">The name of the C# method, such as <c>nameof(Device.TurnOnAsync)</c>.</param>
    public static string GetPropertyName(string methodName) =>
        methodName.EndsWith("Async", StringComparison.Ordinal) ? methodName[..^5] : methodName;

    /// <summary>
    /// Invokes the method on the bound subject with the provided user-input parameters.
    /// <see cref="MethodParameter.IsRuntimeProvided"/> parameters (e.g., <see cref="CancellationToken"/>)
    /// and <see cref="MethodParameter.IsFromServices"/> parameters are resolved automatically.
    /// </summary>
    /// <param name="parameters">Only parameters where <see cref="MethodParameter.RequiresInput"/> is true.</param>
    /// <param name="serviceProvider">Service provider for resolving [FromServices] parameters.</param>
    /// <param name="cancellationToken">Cancellation token injected into runtime-provided parameters.</param>
    public async Task<object?> InvokeAsync(
        object?[]? parameters,
        IServiceProvider? serviceProvider,
        CancellationToken cancellationToken)
    {
        var resolved = ResolveParameters(parameters, serviceProvider, cancellationToken);
        var result = _invoke(resolved);
        if (result is Task task)
        {
            await task.ConfigureAwait(false);
            return ResultType != null ? GetTaskResult(task) : null;
        }

        return result;
    }

    // An async method returns a subclass of Task<T> (its state machine box); GetProperty finds the inherited Result.
    private static object? GetTaskResult(Task task) =>
        task.GetType().GetProperty("Result")?.GetValue(task);

    private object?[] ResolveParameters(
        object?[]? userParameters,
        IServiceProvider? serviceProvider,
        CancellationToken cancellationToken)
    {
        if (Parameters.Length == 0)
        {
            return [];
        }

        var expectedUserParameterCount = Parameters.Count(p => p.RequiresInput);
        var actualUserParameterCount = userParameters?.Length ?? 0;
        if (actualUserParameterCount != expectedUserParameterCount)
        {
            throw new ArgumentException(
                $"Expected {expectedUserParameterCount} user parameter(s) but received {actualUserParameterCount}.",
                nameof(userParameters));
        }

        var resolved = new object?[Parameters.Length];
        var userIndex = 0;

        for (var i = 0; i < Parameters.Length; i++)
        {
            var parameter = Parameters[i];
            if (parameter.IsRuntimeProvided)
            {
                resolved[i] = parameter.Type == typeof(CancellationToken)
                    ? cancellationToken
                    : null;
            }
            else if (parameter.IsFromServices)
            {
                var service = serviceProvider?.GetService(parameter.Type);
                if (service == null && !parameter.IsNullable)
                {
                    throw new InvalidOperationException(
                        $"Service '{parameter.Type.Name}' not found for parameter '{parameter.Name}'.");
                }
                resolved[i] = service;
            }
            else
            {
                resolved[i] = userParameters![userIndex++];
            }
        }

        return resolved;
    }
}
