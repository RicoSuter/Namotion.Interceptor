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

    /// <summary>Makes <see cref="StartAsync"/> wait for <see cref="StartGate"/> without honoring its token.</summary>
    public bool StartIgnoresToken { get; init; }

    /// <summary>Blocks <see cref="StoppingAsync"/> until completed.</summary>
    public TaskCompletionSource? StoppingGate { get; init; }

    /// <summary>Makes <see cref="StoppingAsync"/> wait for <see cref="StoppingGate"/> without honoring its token.</summary>
    public bool StoppingIgnoresToken { get; init; }

    /// <summary>Runs at the end of <see cref="StoppingAsync"/> with its token.</summary>
    public Func<CancellationToken, Task>? StoppingAction { get; init; }

    /// <summary>The phase that throws after it is recorded.</summary>
    public string? ThrowInPhase { get; init; }

    /// <summary>The token passed to <see cref="StartAsync"/>, which a <c>BackgroundService</c> links into its <c>ExecuteAsync</c>.</summary>
    public CancellationToken StartToken { get; private set; }

    /// <summary>Whether the token passed to <see cref="StopAsync"/> was already canceled; null before the call.</summary>
    public bool? StopTokenWasCanceled { get; private set; }

    public Task StartingAsync(CancellationToken cancellationToken) => RecordAsync("Starting", null, false, cancellationToken);

    public Task StartAsync(CancellationToken cancellationToken)
    {
        StartToken = cancellationToken;
        return RecordAsync("Start", StartGate, StartIgnoresToken, cancellationToken);
    }

    public Task StartedAsync(CancellationToken cancellationToken) => RecordAsync("Started", null, false, cancellationToken);

    public async Task StoppingAsync(CancellationToken cancellationToken)
    {
        await RecordAsync("Stopping", StoppingGate, StoppingIgnoresToken, cancellationToken);
        if (StoppingAction is not null)
        {
            await StoppingAction(cancellationToken);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        StopTokenWasCanceled = cancellationToken.IsCancellationRequested;
        return RecordAsync("Stop", null, false, cancellationToken);
    }

    public virtual Task StoppedAsync(CancellationToken cancellationToken) => RecordAsync("Stopped", null, false, cancellationToken);

    public override string ToString() => _name;

    private async Task RecordAsync(string phase, TaskCompletionSource? gate, bool gateIgnoresToken, CancellationToken cancellationToken)
    {
        _recorder.Record(_name, phase);
        if (gate is not null)
        {
            await (gateIgnoresToken ? gate.Task : gate.Task.WaitAsync(cancellationToken));
        }

        if (phase == ThrowInPhase)
        {
            throw new InvalidOperationException($"{_name}:{phase} failed.");
        }
    }
}
