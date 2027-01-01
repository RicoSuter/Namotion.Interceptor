using Microsoft.Extensions.Time.Testing;

namespace Namotion.Devices.RtspCameras.Tests.Testing;

/// <summary>
/// A fake clock whose timers can be changed by several threads at once, like those of the system clock. A timer of
/// <see cref="FakeTimeProvider"/> can then also fire at a time that was replaced, and a connection does that when the first
/// packet arrives together with the answer to PLAY.
/// </summary>
internal class TestClock : FakeTimeProvider
{
    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
        new SynchronizedTimer(base.CreateTimer(callback, state, dueTime, period));

    private sealed class SynchronizedTimer(ITimer timer) : ITimer
    {
        private readonly Lock _lock = new();

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            lock (_lock)
            {
                return timer.Change(dueTime, period);
            }
        }

        public void Dispose()
        {
            lock (_lock)
            {
                timer.Dispose();
            }
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
