using Microsoft.Extensions.Time.Testing;

namespace HomeBlaze.Samples.Tests.Testing;

/// <summary>A fake clock that counts the created timers, so that a test sees when a service has started to wait.</summary>
internal sealed class CountingTimeProvider(DateTimeOffset now) : FakeTimeProvider(now)
{
    private int _timerCount;
    private Action? _onNextTimeZoneRead;

    public int TimerCount => Volatile.Read(ref _timerCount);

    public override TimeZoneInfo LocalTimeZone
    {
        get
        {
            Interlocked.Exchange(ref _onNextTimeZoneRead, null)?.Invoke();
            return base.LocalTimeZone;
        }
    }

    /// <summary>Runs the action when the time zone is read the next time, which a house does in the middle of an update.</summary>
    public void RunOnNextTimeZoneRead(Action action) => Volatile.Write(ref _onNextTimeZoneRead, action);

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = base.CreateTimer(callback, state, dueTime, period);
        Interlocked.Increment(ref _timerCount);
        return timer;
    }
}
