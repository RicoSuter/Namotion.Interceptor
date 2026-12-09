using System.Threading.Channels;
using HomeBlaze.Abstractions.Messaging;

namespace HomeBlaze.Services.Diagnostics;

/// <summary>
/// Queues the events of an <see cref="IEventBus"/> on the publishing thread, which never waits: the observer
/// drops an event, and counts it, when the queue is full. <see cref="Stop"/> unsubscribes and completes the reader;
/// disposing also stops, and releases the store for the next capture.
/// </summary>
internal sealed class RecentEventCapture : IDisposable
{
    private readonly RecentEventStore _store;
    private readonly IEventBus _eventBus;
    private readonly Channel<SubjectEvent> _channel = Channel.CreateBounded<SubjectEvent>(
        new BoundedChannelOptions(RecentEventStore.QueueCapacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true
        });

    private IDisposable? _subscription;
    private int _stopped;

    internal RecentEventCapture(RecentEventStore store, IEventBus eventBus)
    {
        _store = store;
        _eventBus = eventBus;
    }

    /// <summary>The queued events in the order they were published.</summary>
    internal ChannelReader<SubjectEvent> Reader => _channel.Reader;

    internal void Start()
    {
        _subscription = _eventBus.Subscribe(new Observer(this));
    }

    /// <summary>
    /// Unsubscribes and completes the reader, so its consumer can add the queued events and end. The store stays owned
    /// until this capture is disposed, so no other consumer adds entries meanwhile.
    /// </summary>
    internal void Stop()
    {
        if (Interlocked.Exchange(ref _stopped, 1) == 1)
        {
            return;
        }

        _subscription?.Dispose();
        _channel.Writer.TryComplete();
    }

    public void Dispose()
    {
        Stop();
        _store.ReleaseCapture(this);
    }

    private void OnEvent(SubjectEvent subjectEvent)
    {
        // Unlocked read of the capacity: nothing is queued while the log is turned off.
        if (_store.Capacity == 0)
        {
            return;
        }

        // A relay that started before Stop may still deliver afterwards; that is not a full queue.
        if (!_channel.Writer.TryWrite(subjectEvent) && Volatile.Read(ref _stopped) == 0)
        {
            _store.CountDropped();
        }
    }

    private sealed class Observer(RecentEventCapture capture) : IObserver<SubjectEvent>
    {
        public void OnNext(SubjectEvent value) => capture.OnEvent(value);

        public void OnError(Exception error)
        {
        }

        public void OnCompleted()
        {
        }
    }
}
