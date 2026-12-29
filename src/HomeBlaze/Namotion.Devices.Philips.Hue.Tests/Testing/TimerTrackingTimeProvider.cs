using System.Collections.Concurrent;
using Microsoft.Extensions.Time.Testing;
using Namotion.Interceptor.Testing;

namespace Namotion.Devices.Philips.Hue.Tests.Testing;

/// <summary>
/// A <see cref="FakeTimeProvider"/> that knows its timers, so that a test advances the time only once the code under
/// test waits: advancing before the timer exists would not fire it.
/// </summary>
internal sealed class TimerTrackingTimeProvider : FakeTimeProvider
{
    private readonly ConcurrentDictionary<TimeSpan, bool> _dueTimes = new();

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = base.CreateTimer(callback, state, dueTime, period);
        _dueTimes[dueTime] = true;
        return timer;
    }

    /// <summary>
    /// Waits until a timer of <paramref name="duration"/> was created that <see cref="FireTimerAsync"/> did not fire yet.
    /// </summary>
    [AssertionMethod]
    public Task WaitForTimerAsync(TimeSpan duration) =>
        AsyncTestHelpers.WaitUntilAsync(() => _dueTimes.ContainsKey(duration), message: $"No timer of {duration} was created.");

    /// <summary>
    /// Waits for a timer of <paramref name="duration"/> and advances the time by this duration.
    /// </summary>
    [AssertionMethod]
    public async Task FireTimerAsync(TimeSpan duration)
    {
        await WaitForTimerAsync(duration);
        foreach (var dueTime in _dueTimes.Keys.Where(dueTime => dueTime <= duration))
        {
            _dueTimes.TryRemove(dueTime, out _);
        }

        Advance(duration);
    }
}
