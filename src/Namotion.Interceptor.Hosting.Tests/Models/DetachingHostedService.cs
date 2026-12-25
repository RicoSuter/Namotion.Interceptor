using Microsoft.Extensions.Hosting;

namespace Namotion.Interceptor.Hosting.Tests.Models;

/// <summary>
/// A hosted service of the host that detaches <paramref name="service"/> from <paramref name="subject"/> with an
/// uncancelable token when it stops, and ignores a canceled detach.
/// </summary>
public sealed class DetachingHostedService(IInterceptorSubject subject, IHostedService service) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        try
        {
            await subject.DetachHostedServiceAsync(service, CancellationToken.None);
        }
        catch (OperationCanceledException)
        {
            // Refused while the host stops; the host stop stops the service instead.
        }
    }
}
