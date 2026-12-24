using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace Namotion.Devices.Wallbox;

/// <summary>
/// Applies writes one after the other, in the order they were queued, without blocking a thread that queues or drains: a drain applies
/// also the writes that other threads queue while it runs, and a thread that finds a drain running returns at once.
/// </summary>
internal sealed class StateWriteQueue(ILogger logger)
{
    private readonly ConcurrentQueue<Action> _writes = new();
    private int _isDraining;
    private int _drainingThreadId;

    /// <summary>
    /// Queues a write, which the next drain applies.
    /// </summary>
    public void Enqueue(Action write) => _writes.Enqueue(write);

    /// <summary>
    /// Queues a write and drains.
    /// </summary>
    public void Post(Action write)
    {
        _writes.Enqueue(write);
        Drain();
    }

    /// <summary>
    /// Applies the queued writes, unless a drain is running, also one further up the stack of this thread: that drain then applies them.
    /// A write that throws is logged and the next one is applied.
    /// </summary>
    public void Drain()
    {
        // The queue is checked again after the flag is released, so that a write that another thread queued while it found the flag set is
        // not left behind.
        while (!_writes.IsEmpty && Interlocked.CompareExchange(ref _isDraining, 1, 0) == 0)
        {
            _drainingThreadId = Environment.CurrentManagedThreadId;
            try
            {
                while (_writes.TryDequeue(out var write))
                {
                    try
                    {
                        write();
                    }
                    catch (Exception exception)
                    {
                        logger.LogError(exception, "Applying a state change failed");
                    }
                }
            }
            finally
            {
                _drainingThreadId = 0;

                // A full fence: the check of the queue that follows must not be read before the release is visible.
                Interlocked.Exchange(ref _isDraining, 0);
            }
        }
    }

    /// <summary>
    /// Throws an <see cref="InvalidOperationException"/> unless the current thread applies the writes, so that a method that must run only as a
    /// queued write can check it.
    /// </summary>
    public void ThrowIfNotDraining()
    {
        if (Volatile.Read(ref _drainingThreadId) != Environment.CurrentManagedThreadId)
        {
            throw new InvalidOperationException("A state write runs only in a drain of its queue.");
        }
    }
}
