using System.Collections.Concurrent;
using System.Collections.Immutable;
using HomeBlaze.Abstractions.Messaging;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.Services.Messaging;

/// <summary>
/// Relays the events of every subject that enters the graph of the context it is added to, see <see cref="IEventBus"/>.
/// Add it to the context before the graph is built so the subjects present at startup are subscribed.
/// </summary>
public sealed class EventBus : IEventBus, ILifecycleHandler
{
    private readonly ILogger<EventBus>? _logger;
    private readonly ConcurrentDictionary<IInterceptorSubject, IDisposable[]> _handles = new(ReferenceEqualityComparer.Instance);
    private ImmutableArray<IObserver<SubjectEvent>> _observers = [];

    public EventBus(ILogger<EventBus>? logger = null)
    {
        _logger = logger;
    }

    internal int SubscribedSubjectCount => _handles.Count;

    /// <inheritdoc />
    public IDisposable Subscribe(IObserver<SubjectEvent> observer)
    {
        ArgumentNullException.ThrowIfNull(observer);
        ImmutableInterlocked.Update(ref _observers, static (observers, added) => observers.Add(added), observer);
        return new Subscription(this, observer);
    }

    /// <inheritdoc />
    public void HandleLifecycleChange(SubjectLifecycleChange change)
    {
        // Runs under the lifecycle graph lock, so an exception must not escape and no lock is held across the
        // Subscribe and Dispose calls into the sources.
        try
        {
            if (change.IsContextAttach)
            {
                Attach(change.Subject);
            }
            else if (change.IsContextDetach)
            {
                Detach(change.Subject);
            }
        }
        catch (Exception exception)
        {
            _logger?.LogWarning(exception, "The event bus failed to handle a lifecycle change of {SubjectType}.", change.Subject.GetType());
        }
    }

    private void Attach(IInterceptorSubject subject)
    {
        var eventTypes = SubjectEvents.GetEventTypes(subject.GetType());
        if (eventTypes.IsEmpty)
        {
            return;
        }

        var handles = new List<IDisposable>(eventTypes.Length);
        foreach (var eventType in eventTypes)
        {
            try
            {
                handles.Add(SubjectEvents.Subscribe(subject, eventType, @event => Relay(subject, @event)));
            }
            catch (Exception exception)
            {
                _logger?.LogWarning(exception, "The event bus failed to subscribe to {EventType} of {SubjectType}.", eventType, subject.GetType());
            }
        }

        if (handles.Count == 0)
        {
            return;
        }

        var handleArray = handles.ToArray();
        if (!_handles.TryAdd(subject, handleArray))
        {
            DisposeHandles(handleArray, subject);
        }
    }

    private void Detach(IInterceptorSubject subject)
    {
        if (_handles.TryRemove(subject, out var handles))
        {
            DisposeHandles(handles, subject);
        }
    }

    private void DisposeHandles(IDisposable[] handles, IInterceptorSubject subject)
    {
        for (var index = 0; index < handles.Length; index++)
        {
            try
            {
                handles[index].Dispose();
            }
            catch (Exception exception)
            {
                _logger?.LogWarning(exception, "The event bus failed to dispose an event subscription of {SubjectType}.", subject.GetType());
            }
        }
    }

    private void Relay(IInterceptorSubject subject, IEvent @event)
    {
        var subjectEvent = new SubjectEvent(subject, @event);
        foreach (var observer in _observers)
        {
            try
            {
                observer.OnNext(subjectEvent);
            }
            catch (Exception exception)
            {
                _logger?.LogWarning(exception, "An observer of the event bus failed on {EventType} of {SubjectType}.", @event.GetType(), subject.GetType());
            }
        }
    }

    private sealed class Subscription(EventBus bus, IObserver<SubjectEvent> observer) : IDisposable
    {
        private IObserver<SubjectEvent>? _observer = observer;

        public void Dispose()
        {
            var removed = Interlocked.Exchange(ref _observer, null);
            if (removed is not null)
            {
                ImmutableInterlocked.Update(ref bus._observers, static (observers, item) => observers.Remove(item), removed);
            }
        }
    }
}
