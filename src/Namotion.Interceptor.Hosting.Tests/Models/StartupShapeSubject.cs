using Microsoft.Extensions.Hosting;
using Namotion.Interceptor.Attributes;

namespace Namotion.Interceptor.Hosting.Tests.Models;

[InterceptorSubject]
public partial class StartupShapeSubject : IHostedService
{
    public StartupRendezvous? Rendezvous { get; set; }

    public Task StartAsync(CancellationToken cancellationToken)
        => Rendezvous?.ArriveAndWaitAsync() ?? Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
