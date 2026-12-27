using Microsoft.Extensions.Hosting;

namespace Namotion.Interceptor.Hosting.Tests.Models;

/// <summary>
/// A background service with lifecycle hooks whose execution throws once it started, recording as <c>"f"</c>.
/// </summary>
public sealed class FaultingLifecycleBackgroundService : BackgroundService, IHostedLifecycleService
{
    private const string Name = "f";
    private readonly LifecycleRecorder _recorder;

    public FaultingLifecycleBackgroundService(LifecycleRecorder recorder)
    {
        _recorder = recorder;
    }

    /// <summary>Makes <see cref="StoppingAsync"/> throw after it is recorded.</summary>
    public bool StoppingThrows { get; init; }

    public Task StartingAsync(CancellationToken cancellationToken) => Record("Starting");

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        _recorder.Record(Name, "Start");
        return base.StartAsync(cancellationToken);
    }

    public Task StartedAsync(CancellationToken cancellationToken) => Record("Started");

    public Task StoppingAsync(CancellationToken cancellationToken)
    {
        _recorder.Record(Name, "Stopping");
        return StoppingThrows ? throw new InvalidOperationException("f:Stopping failed.") : Task.CompletedTask;
    }

    public override Task StopAsync(CancellationToken cancellationToken)
    {
        _recorder.Record(Name, "Stop");
        return base.StopAsync(cancellationToken);
    }

    public Task StoppedAsync(CancellationToken cancellationToken) => Record("Stopped");

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        throw new InvalidOperationException("f:Execute failed.");
    }

    private Task Record(string phase)
    {
        _recorder.Record(Name, phase);
        return Task.CompletedTask;
    }
}
