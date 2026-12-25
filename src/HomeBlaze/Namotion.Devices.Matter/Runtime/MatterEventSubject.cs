using System.Collections.Immutable;
using Microsoft.Extensions.Logging;

namespace Namotion.Devices.Matter.Runtime;

/// <summary>
/// The observers of a stream of Matter events, published to by the single event consumer: every observer gets every
/// value, and one that throws is logged and stays subscribed. Subscribing and unsubscribing are safe from any thread;
/// publishing does not allocate.
/// </summary>
internal sealed class MatterEventSubject<T> : IObservable<T>
{
    private readonly Lock _lock = new();

    // Replaced under _lock, read without it by the publisher: an observer that subscribes while a value is published may miss it.
    private ImmutableArray<IObserver<T>> _observers = [];
    private bool _isCompleted;

    /// <summary>Creates a completed subject, whose subscribers complete at once.</summary>
    public static MatterEventSubject<T> CreateCompleted() => new() { _isCompleted = true };

    /// <inheritdoc />
    public IDisposable Subscribe(IObserver<T> observer)
    {
        ArgumentNullException.ThrowIfNull(observer);
        lock (_lock)
        {
            if (!_isCompleted)
            {
                _observers = _observers.Add(observer);
                return new Subscription(this, observer);
            }
        }

        observer.OnCompleted();
        return Subscription.Empty;
    }

    /// <summary>
    /// Gets the values of a type. Named like the Rx operator, which the generated cluster subjects call, so that they bind
    /// to this method: the Rx operator would unsubscribe an observer that throws.
    /// </summary>
    public IObservable<TValue> OfType<TValue>()
        where TValue : T
        => new FilteredObservable<TValue>(this);

    /// <summary>Publishes a value to every observer; an observer that throws is logged.</summary>
    public void Publish(T value, ILogger logger)
    {
        foreach (var observer in _observers)
        {
            try
            {
                observer.OnNext(value);
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "The observer {Observer} of a Matter event failed: {Event}.", Describe(observer), value);
            }
        }
    }

    /// <summary>Completes every observer once; later subscribers complete at once. An observer that throws is logged.</summary>
    public void Complete(ILogger logger)
    {
        ImmutableArray<IObserver<T>> observers;
        lock (_lock)
        {
            if (_isCompleted)
            {
                return;
            }

            _isCompleted = true;
            observers = _observers;
            _observers = [];
        }

        foreach (var observer in observers)
        {
            try
            {
                observer.OnCompleted();
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "The observer {Observer} of Matter events failed when they completed.", Describe(observer));
            }
        }
    }

    private static string? Describe(object observer)
        => (observer is IObserverWrapper wrapper ? wrapper.Observer : observer).GetType().FullName;

    private void Unsubscribe(IObserver<T> observer)
    {
        lock (_lock)
        {
            _observers = _observers.Remove(observer);
        }
    }

    /// <summary>An observer that forwards to the observer a subscriber passed, which a failure names.</summary>
    private interface IObserverWrapper
    {
        object Observer { get; }
    }

    private sealed class Subscription(MatterEventSubject<T>? subject, IObserver<T>? observer) : IDisposable
    {
        public static readonly Subscription Empty = new(null, null);

        private int _isDisposed;

        public void Dispose()
        {
            if (subject is not null && observer is not null && Interlocked.Exchange(ref _isDisposed, 1) == 0)
            {
                subject.Unsubscribe(observer);
            }
        }
    }

    private sealed class FilteredObservable<TValue>(MatterEventSubject<T> subject) : IObservable<TValue>
        where TValue : T
    {
        public IDisposable Subscribe(IObserver<TValue> observer)
        {
            ArgumentNullException.ThrowIfNull(observer);
            return subject.Subscribe(new FilteredObserver<TValue>(observer));
        }
    }

    private sealed class FilteredObserver<TValue>(IObserver<TValue> observer) : IObserver<T>, IObserverWrapper
        where TValue : T
    {
        public object Observer => observer;

        public void OnNext(T value)
        {
            if (value is TValue item)
            {
                observer.OnNext(item);
            }
        }

        public void OnError(Exception error) => observer.OnError(error);

        public void OnCompleted() => observer.OnCompleted();
    }
}
