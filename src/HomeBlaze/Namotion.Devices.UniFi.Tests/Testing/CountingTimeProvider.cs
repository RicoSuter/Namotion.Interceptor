using Microsoft.Extensions.Time.Testing;

namespace Namotion.Devices.UniFi.Tests.Testing;

/// <summary>
/// A <see cref="FakeTimeProvider"/> that counts the timers created on it, so that a test advances the time only once
/// the code under test waits on a timer: advancing before the timer exists would not fire it.
/// </summary>
internal sealed class CountingTimeProvider(DateTimeOffset start) : FakeTimeProvider(start)
{
    private int _timerCount;

    internal int TimerCount => Volatile.Read(ref _timerCount);

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = base.CreateTimer(callback, state, dueTime, period);
        Interlocked.Increment(ref _timerCount);
        return timer;
    }
}
