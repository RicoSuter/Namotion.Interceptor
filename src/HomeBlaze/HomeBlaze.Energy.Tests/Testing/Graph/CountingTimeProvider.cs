using HomeBlaze.Energy.Control;
using Microsoft.Extensions.Time.Testing;

namespace HomeBlaze.Energy.Tests.Testing.Graph;

/// <summary>A fake clock that counts the created timers, so that a test sees when a service has started to wait.</summary>
internal sealed class CountingTimeProvider(DateTimeOffset now) : FakeTimeProvider(now)
{
    private int _timerCount;
    private int _controlTimerCount;
    private long _setBackTicks;

    public int TimerCount => Volatile.Read(ref _timerCount);

    /// <summary>The number of timers without those of the control, which waits in an interval of its own.</summary>
    public int SimulationTimerCount => TimerCount - ControlTimerCount;

    /// <summary>The number of timers of the control.</summary>
    public int ControlTimerCount => Volatile.Read(ref _controlTimerCount);

    // The base class wrongly sets it back with the clock.
    public override long GetTimestamp() => base.GetTimestamp() + _setBackTicks;

    /// <summary>Sets the clock back, which does not change how much time has passed.</summary>
    public void SetClockBack(TimeSpan duration)
    {
        AdjustTime(GetUtcNow() - duration);
        _setBackTicks += duration.Ticks;
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = base.CreateTimer(callback, state, dueTime, period);
        if (dueTime == ControlLoop.Interval)
        {
            Interlocked.Increment(ref _controlTimerCount);
        }

        Interlocked.Increment(ref _timerCount);
        return timer;
    }
}
