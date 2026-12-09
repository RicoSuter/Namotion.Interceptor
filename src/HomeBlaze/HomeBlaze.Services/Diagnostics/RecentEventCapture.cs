using System.Threading.Channels;
using HomeBlaze.Abstractions.Messaging;

namespace HomeBlaze.Services.Diagnostics;

/// <summary>
/// Queues the events of an <see cref="IEventBus"/> on the publishing thread, which never waits: the observer
/// drops an event, and counts it, when the queue is full. Disposing unsubscribes and completes the reader.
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
    private int _disposed;

    internal RecentEventCapture(RecentEventStore store, IEventBus eventBus)
    {
        _store = store;
        _eventBus = eventBus;
    }

    /// <summary>The queued events in the order they were published.</summary>
    internal ChannelReader<SubjectEvent> Reader => _channel.Reader;

    internal void Start()
    {
        var subscription = _eventBus.Subscribe(new Observer(this));
        _subscription = subscription;
        if (Volatile.Read(ref _disposed) == 1)
        {
            // Disposed while subscribing.
            subscription.Dispose();
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        _subscription?.Dispose();
        _channel.Writer.TryComplete();
        _store.ReleaseCapture(this);
    }

    private void OnEvent(SubjectEvent subjectEvent)
    {
        // Unlocked read of the capacity: nothing is queued while the log is turned off.
        if (_store.Capacity == 0)
        {
            return;
        }

        if (!_channel.Writer.TryWrite(subjectEvent))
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
