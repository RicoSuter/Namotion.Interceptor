using System.Collections.Concurrent;
using Microsoft.Extensions.Time.Testing;
using Namotion.Interceptor.Testing;

namespace Namotion.Devices.RtspCameras.Tests.Testing;

/// <summary>A fake clock that a test advances only once the timer it expects exists.</summary>
internal sealed class TimerRecordingTimeProvider : FakeTimeProvider
{
    private readonly ConcurrentQueue<TimeSpan> _dueTimes = new();

    /// <summary>How many timers were created so far.</summary>
    public int TimerCount => _dueTimes.Count;

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = base.CreateTimer(callback, state, dueTime, period);
        _dueTimes.Enqueue(dueTime);
        return timer;
    }

    public Task WaitForTimerAsync(TimeSpan dueTime) => AsyncTestHelpers.WaitUntilAsync(() => _dueTimes.Contains(dueTime));
}
