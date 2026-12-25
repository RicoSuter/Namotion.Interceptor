using Microsoft.Extensions.Time.Testing;
using Namotion.Devices.Matter.ThreadNetwork;

namespace Namotion.Devices.Matter.Tests.ThreadNetwork;

/// <summary>
/// A clock that tests advance. It counts the waits between two checks of the border router, so a test knows when the
/// checks are idle, and runs an action when a request to the border router has ended, before the check looks at its
/// answer or its error.
/// </summary>
internal sealed class ThreadBorderRouterTimeProvider : FakeTimeProvider
{
    private int _waitCount;

    /// <summary>Gets how many times the checks began to wait for the next one.</summary>
    public int WaitCount => Volatile.Read(ref _waitCount);

    /// <summary>
    /// Gets or sets what runs when the timeout of a request is disposed: once its answer was read or the request failed,
    /// and before the check looks at the result.
    /// </summary>
    public Action? RequestAnswered { get; set; }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = base.CreateTimer(callback, state, dueTime, period);
        if (dueTime == ThreadBorderRouterConnection.RequestTimeout)
        {
            return new RequestTimer(timer, this);
        }

        if (dueTime == ThreadBorderRouterMonitor.CheckInterval)
        {
            Interlocked.Increment(ref _waitCount);
        }

        return timer;
    }

    private sealed class RequestTimer(ITimer timer, ThreadBorderRouterTimeProvider timeProvider) : ITimer
    {
        public bool Change(TimeSpan dueTime, TimeSpan period) => timer.Change(dueTime, period);

        public void Dispose()
        {
            timer.Dispose();
            timeProvider.RequestAnswered?.Invoke();
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
