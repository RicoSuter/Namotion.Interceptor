using System.Collections.Concurrent;
using Microsoft.Extensions.Time.Testing;

namespace Namotion.Devices.Nut.Tests.Testing;

/// <summary>
/// A <see cref="FakeTimeProvider"/> that records the timers created on it, so that a test advances the time only once
/// the code under test waits on a timer: advancing before the timer exists would not fire it.
/// </summary>
internal sealed class CountingTimeProvider(DateTimeOffset start) : FakeTimeProvider(start)
{
    private readonly ConcurrentQueue<TimeSpan> _dueTimes = new();

    /// <summary>The due time of each timer created, in order.</summary>
    internal IReadOnlyList<TimeSpan> DueTimes => _dueTimes.ToArray();

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = base.CreateTimer(callback, state, dueTime, period);
        _dueTimes.Enqueue(dueTime);
        return timer;
    }
}
