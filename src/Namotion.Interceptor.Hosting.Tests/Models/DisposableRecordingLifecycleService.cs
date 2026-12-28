namespace Namotion.Interceptor.Hosting.Tests.Models;

/// <summary>A recording lifecycle service that also records <c>Disposed</c> and can hold its <c>StoppedAsync</c>.</summary>
public sealed class DisposableRecordingLifecycleService : RecordingLifecycleService, IAsyncDisposable
{
    private readonly string _name;
    private readonly LifecycleRecorder _recorder;

    public DisposableRecordingLifecycleService(string name, LifecycleRecorder recorder)
        : base(name, recorder)
    {
        _name = name;
        _recorder = recorder;
    }

    /// <summary>Awaited inside <see cref="StoppedAsync"/> without honoring its token.</summary>
    public Task? StoppedHold { get; init; }

    /// <summary>Runs at the end of <see cref="StoppedAsync"/>.</summary>
    public Func<Task>? StoppedAction { get; init; }

    public override async Task StoppedAsync(CancellationToken cancellationToken)
    {
        await base.StoppedAsync(cancellationToken);
        if (StoppedHold is not null)
        {
            await StoppedHold;
        }

        if (StoppedAction is not null)
        {
            await StoppedAction();
        }

        _recorder.Record(_name, "StoppedReturned");
    }

    public ValueTask DisposeAsync()
    {
        _recorder.Record(_name, "Disposed");
        return ValueTask.CompletedTask;
    }
}
