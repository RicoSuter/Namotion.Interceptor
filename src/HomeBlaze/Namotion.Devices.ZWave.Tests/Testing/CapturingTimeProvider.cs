namespace Namotion.Devices.ZWave.Tests.Testing;

/// <summary>
/// Records the timers it creates and never fires them; a test fires a callback itself, also after its timer was
/// disposed, to stand for a callback that was already running when a later report took the lock.
/// </summary>
internal sealed class CapturingTimeProvider : TimeProvider
{
    private readonly List<CapturedTimer> _timers = [];

    public IReadOnlyList<CapturedTimer> Timers => _timers;

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new CapturedTimer(callback, state);
        _timers.Add(timer);
        return timer;
    }

    internal sealed class CapturedTimer(TimerCallback callback, object? state) : ITimer
    {
        public bool IsDisposed { get; private set; }

        public void Fire() => callback(state);

        public bool Change(TimeSpan dueTime, TimeSpan period) => !IsDisposed;

        public void Dispose() => IsDisposed = true;

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
