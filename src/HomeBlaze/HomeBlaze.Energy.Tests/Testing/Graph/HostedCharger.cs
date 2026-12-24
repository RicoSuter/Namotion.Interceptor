using Microsoft.Extensions.Hosting;

namespace HomeBlaze.Energy.Tests.Testing.Graph;

/// <summary>A charger that polls its cloud as a hosted service, so that it takes no command after the host has stopped it.</summary>
public class HostedCharger(TimeProvider timeProvider) : SteerableCharger(timeProvider), IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken)
    {
        IsReachable = false;
        Poll();
        return Task.CompletedTask;
    }
}
