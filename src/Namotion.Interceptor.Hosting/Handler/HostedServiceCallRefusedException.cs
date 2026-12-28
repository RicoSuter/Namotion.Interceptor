namespace Namotion.Interceptor.Hosting.Handler;

/// <summary>
/// The cancellation an awaited attach or detach that the shutdown refused completes with. Its own type, so a hook that
/// awaited such a call and let it escape is told apart from a hook that failed, whatever token either carries.
/// </summary>
internal sealed class HostedServiceCallRefusedException(CancellationToken cancellationToken)
    : OperationCanceledException("The hosted service handler is shutting down and refused the call.", cancellationToken);
