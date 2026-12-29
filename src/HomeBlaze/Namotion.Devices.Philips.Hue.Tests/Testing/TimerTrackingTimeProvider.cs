using Microsoft.Extensions.Time.Testing;
using Namotion.Interceptor.Testing;

namespace Namotion.Devices.Philips.Hue.Tests.Testing;

/// <summary>
/// A <see cref="FakeTimeProvider"/> that knows its pending timers, so that a test advances the time only once the code
/// under test waits: advancing before the timer exists would not fire it.
/// </summary>
internal sealed class TimerTrackingTimeProvider : FakeTimeProvider
{
    private readonly Lock _lock = new();
    private readonly List<TrackedTimer> _pendingTimers = [];

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new TrackedTimer(this, dueTime);
        timer.Inner = base.CreateTimer(_ =>
        {
            Remove(timer);
            callback(state);
        }, null, dueTime, period);

        lock (_lock)
        {
            _pendingTimers.Add(timer);
        }

        return timer;
    }

    /// <summary>
    /// Waits until a timer of <paramref name="duration"/> is pending.
    /// </summary>
    [AssertionMethod]
    public Task WaitForTimerAsync(TimeSpan duration) =>
        AsyncTestHelpers.WaitUntilAsync(() =>
        {
            lock (_lock)
            {
                return _pendingTimers.Exists(timer => timer.Duration == duration);
            }
        }, message: $"No timer of {duration} is pending.");

    /// <summary>
    /// Waits until a timer of <paramref name="duration"/> is pending and advances the time by this duration.
    /// </summary>
    [AssertionMethod]
    public async Task FireTimerAsync(TimeSpan duration)
    {
        await WaitForTimerAsync(duration);
        Advance(duration);
    }

    private void Remove(TrackedTimer timer)
    {
        lock (_lock)
        {
            _pendingTimers.Remove(timer);
        }
    }

    private sealed class TrackedTimer(TimerTrackingTimeProvider owner, TimeSpan duration) : ITimer
    {
        public ITimer Inner { get; set; } = null!;

        public TimeSpan Duration => duration;

        public bool Change(TimeSpan dueTime, TimeSpan period) => throw new NotSupportedException();

        public void Dispose()
        {
            owner.Remove(this);
            Inner.Dispose();
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
