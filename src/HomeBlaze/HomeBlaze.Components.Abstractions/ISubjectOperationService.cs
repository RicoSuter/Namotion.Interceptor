using HomeBlaze.Authorization.Abstractions;
using Namotion.Interceptor;

namespace HomeBlaze.Components.Abstractions;

/// <summary>
/// Runs an operation or query of a subject for the viewer of the circuit and shows them what kept it from completing.
/// </summary>
public interface ISubjectOperationService
{
    /// <summary>
    /// Runs the method without a prompt when <see cref="IUserPermissions.CanInvoke"/> allows it right before it starts.
    /// A refusal, also for a subject without such a method, shows the message box titled "Not allowed", and a failure the
    /// error dialog, unless <paramref name="cancellationToken"/> is canceled. Never throws for a failing method.
    /// </summary>
    /// <remarks>
    /// Exceptions thrown while showing a dialog propagate to the caller, such as when the circuit is gone.
    /// </remarks>
    /// <param name="subject">The subject that has the method.</param>
    /// <param name="methodName">The name of the C# method, such as <c>nameof(Device.TurnOnAsync)</c>.</param>
    /// <param name="arguments">The values of the parameters that require input, in their order, or null for none.</param>
    /// <param name="cancellationToken">Passed to the method; once canceled, no error dialog is shown.</param>
    /// <returns>Whether the method completed, was denied or failed, with its return value or exception. Check it before showing success.</returns>
    Task<PermittedOperationResult> InvokeAsync(
        IInterceptorSubject subject, string methodName, object?[]? arguments, CancellationToken cancellationToken);
}
