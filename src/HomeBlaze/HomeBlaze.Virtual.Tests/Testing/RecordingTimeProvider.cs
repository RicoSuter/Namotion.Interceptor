using System.Collections.Concurrent;
using Microsoft.Extensions.Time.Testing;

namespace HomeBlaze.Virtual.Tests.Testing;

/// <summary>A fake time that records how long its timers wait, so that a test can tell that a timer exists.</summary>
internal sealed class RecordingTimeProvider(DateTimeOffset start) : FakeTimeProvider(start)
{
    private readonly ConcurrentQueue<TimeSpan> _dueTimes = new();

    /// <summary>The time until the first tick of each timer, in the order in which they were created.</summary>
    public IReadOnlyList<TimeSpan> DueTimes => _dueTimes.ToArray();

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        // Recorded once the timer exists, as advancing the time before does not fire it.
        var timer = base.CreateTimer(callback, state, dueTime, period);
        _dueTimes.Enqueue(dueTime);
        return timer;
    }
}
