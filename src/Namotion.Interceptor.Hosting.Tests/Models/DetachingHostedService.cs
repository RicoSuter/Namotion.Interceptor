using Microsoft.Extensions.Hosting;

namespace Namotion.Interceptor.Hosting.Tests.Models;

/// <summary>
/// A hosted service of the host that detaches <paramref name="service"/> from <paramref name="subject"/> when it stops,
/// with the stop token of the host when <paramref name="passStopToken"/> is set and an uncancelable token otherwise,
/// and ignores a canceled detach.
/// </summary>
public sealed class DetachingHostedService(IInterceptorSubject subject, IHostedService service, bool passStopToken) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        try
        {
            await subject.DetachHostedServiceAsync(service, passStopToken ? cancellationToken : CancellationToken.None);
        }
        catch (OperationCanceledException)
        {
            // Refused while the host stops; the host stop stops the service instead.
        }
    }
}
