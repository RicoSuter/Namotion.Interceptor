using System.Reactive.Disposables;
using System.Reactive.Subjects;
using HomeBlaze.Abstractions.Messaging;
using HomeBlaze.Services.Messaging;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking;

namespace HomeBlaze.Services.Tests.Messaging;

public class EventBusTests
{
    private static (EventBus Bus, EventHolder Holder) Create()
    {
        var bus = new EventBus();
        var context = InterceptorSubjectContext.Create().WithRegistry().WithLifecycle();
        context.AddService<IEventBus>(bus);
        return (bus, new EventHolder(context));
    }

    [Fact]
    public void WhenSubjectIsAttachedLater_ThenItsEventsAreRelayedWithTheSource()
    {
        // Arrange
        var (bus, holder) = Create();
        var received = new List<SubjectEvent>();
        using var subscription = bus.Subscribe(new ListObserver(received));
        var source = new EventSource();
        holder.Child = source;
        var payload = new TestEvent("a");

        // Act
        source.TestEvents.OnNext(payload);

        // Assert
        var relayed = Assert.Single(received);
        Assert.Same(source, relayed.Source);
        Assert.Same(payload, relayed.Event);
    }

    [Fact]
    public void WhenSubjectPublishesTwoEventTypes_ThenBothAreRelayed()
    {
        // Arrange
        var (bus, holder) = Create();
        var received = new List<SubjectEvent>();
        using var subscription = bus.Subscribe(new ListObserver(received));
        var source = new EventSource();
        holder.Child = source;

        // Act
        source.TestEvents.OnNext(new TestEvent("a"));
        source.OtherEvents.OnNext(new OtherEvent(1));

        // Assert
        Assert.Single(received, relayed => relayed.Event is TestEvent);
        Assert.Single(received, relayed => relayed.Event is OtherEvent);
    }

    [Fact]
    public void WhenSubjectIsDetached_ThenItsEventsAreNoLongerRelayed()
    {
        // Arrange
        var (bus, holder) = Create();
        var received = new List<SubjectEvent>();
        using var subscription = bus.Subscribe(new ListObserver(received));
        var source = new EventSource();
        holder.Child = source;

        // Act
        holder.Child = null;
        source.TestEvents.OnNext(new TestEvent("a"));
        source.OtherEvents.OnNext(new OtherEvent(1));

        // Assert
        Assert.Empty(received);
        Assert.False(source.TestEvents.HasObservers);
        Assert.False(source.OtherEvents.HasObservers);
    }

    [Fact]
    public void WhenSubjectIsDetachedAndAttachedAgain_ThenEachEventIsRelayedOnce()
    {
        // Arrange
        var (bus, holder) = Create();
        var received = new List<SubjectEvent>();
        using var subscription = bus.Subscribe(new ListObserver(received));
        var source = new EventSource();
        holder.Child = source;
        holder.Child = null;
        holder.Child = source;

        // Act
        source.TestEvents.OnNext(new TestEvent("a"));

        // Assert
        Assert.Single(received);
    }

    [Fact]
    public void WhenSubscribeOfSourceThrows_ThenAttachSucceedsAndOtherEventTypesAreRelayed()
    {
        // Arrange
        var (bus, holder) = Create();
        var received = new List<SubjectEvent>();
        using var subscription = bus.Subscribe(new ListObserver(received));
        var source = new EventSource { ThrowOnSubscribeToTestEvents = true };

        // Act
        holder.Child = source;
        source.OtherEvents.OnNext(new OtherEvent(1));

        // Assert
        Assert.Same(source, holder.Child);
        Assert.Equal(1, bus.SubscribedSubjectCount);
        Assert.IsType<OtherEvent>(Assert.Single(received).Event);
    }

    [Fact]
    public void WhenDisposeOfSubscriptionThrows_ThenDetachSucceeds()
    {
        // Arrange
        var (bus, holder) = Create();
        var source = new EventSource { ThrowOnDispose = true };
        holder.Child = source;

        // Act
        holder.Child = null;

        // Assert
        Assert.Null(holder.Child);
        Assert.Equal(0, bus.SubscribedSubjectCount);
        Assert.False(source.TestEvents.HasObservers);
        Assert.False(source.OtherEvents.HasObservers);
    }

    [Fact]
    public void WhenObserverThrows_ThenOtherObserversStillReceiveAndPublisherDoesNotSeeIt()
    {
        // Arrange
        var (bus, holder) = Create();
        var received = new List<SubjectEvent>();
        using var throwing = bus.Subscribe(new ThrowingObserver());
        using var recording = bus.Subscribe(new ListObserver(received));
        var source = new EventSource();
        holder.Child = source;

        // Act
        source.TestEvents.OnNext(new TestEvent("a"));

        // Assert
        Assert.Single(received);
    }

    [Fact]
    public void WhenObserverUnsubscribes_ThenItReceivesNoLaterEvents()
    {
        // Arrange
        var (bus, holder) = Create();
        var received = new List<SubjectEvent>();
        var subscription = bus.Subscribe(new ListObserver(received));
        var source = new EventSource();
        holder.Child = source;
        source.TestEvents.OnNext(new TestEvent("a"));

        // Act
        subscription.Dispose();
        source.TestEvents.OnNext(new TestEvent("b"));

        // Assert
        Assert.Single(received);
    }

    [Fact]
    public void WhenNobodyObserves_ThenPublishingSucceeds()
    {
        // Arrange
        var (bus, holder) = Create();
        var source = new EventSource();
        holder.Child = source;

        // Act
        source.TestEvents.OnNext(new TestEvent("a"));

        // Assert
        Assert.Equal(1, bus.SubscribedSubjectCount);
    }

    [Fact]
    public void WhenSubjectPublishesNoEvents_ThenNoSubscriptionIsKept()
    {
        // Arrange
        var (bus, holder) = Create();

        // Act
        holder.Child = new EventSource();
        var silent = new EventHolder();
        holder.Other = silent;

        // Assert
        Assert.Equal(1, bus.SubscribedSubjectCount);
    }

    private sealed class ListObserver(List<SubjectEvent> received) : IObserver<SubjectEvent>
    {
        public void OnNext(SubjectEvent value) => received.Add(value);

        public void OnError(Exception error)
        {
        }

        public void OnCompleted()
        {
        }
    }

    private sealed class ThrowingObserver : IObserver<SubjectEvent>
    {
        public void OnNext(SubjectEvent value) => throw new InvalidOperationException("observer failure");

        public void OnError(Exception error)
        {
        }

        public void OnCompleted()
        {
        }
    }
}

public sealed record TestEvent(string Value) : IEvent
{
    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.UnixEpoch;
}

public sealed record OtherEvent(int Value) : IEvent
{
    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.UnixEpoch;
}

[InterceptorSubject]
public partial class EventHolder
{
    public partial EventSource? Child { get; set; }

    public partial EventHolder? Other { get; set; }
}

[InterceptorSubject]
public partial class EventSource : IObservable<TestEvent>, IObservable<OtherEvent>
{
    public Subject<TestEvent> TestEvents { get; } = new();

    public Subject<OtherEvent> OtherEvents { get; } = new();

    public bool ThrowOnSubscribeToTestEvents { get; init; }

    public bool ThrowOnDispose { get; init; }

    public IDisposable Subscribe(IObserver<TestEvent> observer)
    {
        if (ThrowOnSubscribeToTestEvents)
        {
            throw new InvalidOperationException("subscribe failure");
        }

        return Wrap(TestEvents.Subscribe(observer));
    }

    public IDisposable Subscribe(IObserver<OtherEvent> observer) => Wrap(OtherEvents.Subscribe(observer));

    private IDisposable Wrap(IDisposable inner) => ThrowOnDispose
        ? Disposable.Create(() =>
        {
            inner.Dispose();
            throw new InvalidOperationException("dispose failure");
        })
        : inner;
}
