using Microsoft.Extensions.Hosting;

namespace Namotion.Interceptor.Hosting.Handler;

/// <summary>
/// Calls the <see cref="IHostedLifecycleService"/> hooks of a hosted service, and does nothing for a service
/// that does not implement them.
/// </summary>
internal static class HostedServiceLifecycleHooks
{
    public static Task StartingAsync(IHostedService service, CancellationToken cancellationToken)
        => service is IHostedLifecycleService lifecycleService ? lifecycleService.StartingAsync(cancellationToken) : Task.CompletedTask;

    public static Task StartedAsync(IHostedService service, CancellationToken cancellationToken)
        => service is IHostedLifecycleService lifecycleService ? lifecycleService.StartedAsync(cancellationToken) : Task.CompletedTask;

    public static Task StoppingAsync(IHostedService service, CancellationToken cancellationToken)
        => service is IHostedLifecycleService lifecycleService ? lifecycleService.StoppingAsync(cancellationToken) : Task.CompletedTask;

    public static Task StoppedAsync(IHostedService service, CancellationToken cancellationToken)
        => service is IHostedLifecycleService lifecycleService ? lifecycleService.StoppedAsync(cancellationToken) : Task.CompletedTask;

    /// <summary>
    /// Whether <paramref name="exception"/> is a cancellation that <paramref name="cancellationToken"/> caused: the
    /// token was canceled, or the exception carries it, as a call refused while the host stops does. Any other
    /// cancellation, such as a client timeout, is a failure.
    /// </summary>
    public static bool IsCanceledBy(Exception exception, CancellationToken cancellationToken)
        => exception is OperationCanceledException canceled
           && (cancellationToken.IsCancellationRequested
               || (cancellationToken.CanBeCanceled && canceled.CancellationToken == cancellationToken));
}
