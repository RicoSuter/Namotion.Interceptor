using Microsoft.Extensions.Hosting;

namespace Namotion.Interceptor.Hosting.Tests.Models;

/// <summary>
/// Records every lifecycle call into a <see cref="LifecycleRecorder"/> before it applies the configured behavior.
/// </summary>
public class RecordingLifecycleService : IHostedLifecycleService
{
    private readonly string _name;
    private readonly LifecycleRecorder _recorder;

    public RecordingLifecycleService(string name, LifecycleRecorder recorder)
    {
        _name = name;
        _recorder = recorder;
    }

    /// <summary>Blocks <see cref="StartAsync"/> until completed.</summary>
    public TaskCompletionSource? StartGate { get; init; }

    /// <summary>Blocks <see cref="StoppingAsync"/> until completed.</summary>
    public TaskCompletionSource? StoppingGate { get; init; }

    /// <summary>Makes <see cref="StoppingAsync"/> wait for <see cref="StoppingGate"/> without honoring its token.</summary>
    public bool StoppingIgnoresToken { get; init; }

    /// <summary>The phase that throws after it is recorded.</summary>
    public string? ThrowInPhase { get; init; }

    public Task StartingAsync(CancellationToken cancellationToken) => RecordAsync("Starting", null, cancellationToken);

    public Task StartAsync(CancellationToken cancellationToken) => RecordAsync("Start", StartGate, cancellationToken);

    public Task StartedAsync(CancellationToken cancellationToken) => RecordAsync("Started", null, cancellationToken);

    public Task StoppingAsync(CancellationToken cancellationToken) => RecordAsync("Stopping", StoppingGate, cancellationToken);

    public Task StopAsync(CancellationToken cancellationToken) => RecordAsync("Stop", null, cancellationToken);

    public Task StoppedAsync(CancellationToken cancellationToken) => RecordAsync("Stopped", null, cancellationToken);

    private async Task RecordAsync(string phase, TaskCompletionSource? gate, CancellationToken cancellationToken)
    {
        _recorder.Record(_name, phase);
        if (gate is not null)
        {
            if (phase == "Stopping" && StoppingIgnoresToken)
            {
                await gate.Task;
            }
            else
            {
                await gate.Task.WaitAsync(cancellationToken);
            }
        }

        if (phase == ThrowInPhase)
        {
            throw new InvalidOperationException($"{_name}:{phase} failed.");
        }
    }
}
