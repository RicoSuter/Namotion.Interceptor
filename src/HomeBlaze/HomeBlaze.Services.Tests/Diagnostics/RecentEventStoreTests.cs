using System.Text.Json;
using HomeBlaze.Abstractions.Messaging;
using HomeBlaze.Services.Diagnostics;
using Namotion.Interceptor;
using Xunit;

namespace HomeBlaze.Services.Tests.Diagnostics;

public class RecentEventStoreTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);

    private sealed class FakeEventBus : IEventBus
    {
        private readonly List<IObserver<SubjectEvent>> _observers = [];

        public IObserver<SubjectEvent>? LastObserver { get; private set; }

        public int ObserverCount => _observers.Count;

        public IDisposable Subscribe(IObserver<SubjectEvent> observer)
        {
            _observers.Add(observer);
            LastObserver = observer;
            return new Subscription(this, observer);
        }

        public void Publish(SubjectEvent subjectEvent)
        {
            foreach (var observer in _observers.ToArray())
            {
                observer.OnNext(subjectEvent);
            }
        }

        private sealed class Subscription(FakeEventBus bus, IObserver<SubjectEvent> observer) : IDisposable
        {
            public void Dispose() => bus._observers.Remove(observer);
        }
    }

    private sealed class TestEvent : IEvent
    {
        public DateTimeOffset Timestamp { get; } = Start;
    }

    private static RecentEventEntry CreateEntry(int offsetSeconds, string? path = "Root/Sensor", string eventType = "TestEvent") =>
        new(Start.AddSeconds(offsetSeconds), path, "Sensor", eventType, JsonDocument.Parse("{}").RootElement.Clone());

    private static SubjectEvent CreateSubjectEvent() => new(null!, new TestEvent());

    [Fact]
    public void WhenEntriesExceedCapacity_ThenOldestAreDropped()
    {
        // Arrange
        var store = new RecentEventStore();
        store.Configure(3);

        // Act
        for (var index = 0; index < 5; index++)
        {
            store.Add(CreateEntry(index));
        }

        // Assert
        var entries = store.GetEntries(null, null, null, 10);
        Assert.Equal(3, store.Count);
        Assert.Equal([Start.AddSeconds(4), Start.AddSeconds(3), Start.AddSeconds(2)], entries.Select(entry => entry.Timestamp));
    }

    [Fact]
    public void WhenCapacityIsReduced_ThenNewestAreKept()
    {
        // Arrange
        var store = new RecentEventStore();
        for (var index = 0; index < 5; index++)
        {
            store.Add(CreateEntry(index));
        }

        // Act
        store.Configure(2);

        // Assert
        var entries = store.GetEntries(null, null, null, 10);
        Assert.Equal(2, store.Capacity);
        Assert.Equal([Start.AddSeconds(4), Start.AddSeconds(3)], entries.Select(entry => entry.Timestamp));
    }

    [Fact]
    public void WhenFilteringBySubjectPath_ThenPrefixMatchesIgnoringCaseAndNullPathsNeverMatch()
    {
        // Arrange
        var store = new RecentEventStore();
        store.Add(CreateEntry(0, "Root/Kitchen/Lamp"));
        store.Add(CreateEntry(1, "Root/Garage/Door"));
        store.Add(CreateEntry(2, null));

        // Act
        var entries = store.GetEntries("root/kitchen", null, null, 10);
        var allWithPrefix = store.GetEntries("Root", null, null, 10);

        // Assert
        Assert.Equal("Root/Kitchen/Lamp", Assert.Single(entries).SubjectPath);
        Assert.Equal(2, allWithPrefix.Count);
        Assert.DoesNotContain(allWithPrefix, entry => entry.SubjectPath is null);
    }

    [Fact]
    public void WhenFilteringByEventTypeAndSince_ThenOnlyMatchingEntriesAreReturnedNewestFirst()
    {
        // Arrange
        var store = new RecentEventStore();
        store.Add(CreateEntry(0, eventType: "Alarm"));
        store.Add(CreateEntry(1, eventType: "Other"));
        store.Add(CreateEntry(2, eventType: "ALARM"));
        store.Add(CreateEntry(3, eventType: "Alarm"));

        // Act
        var entries = store.GetEntries(null, "alarm", Start.AddSeconds(2), 10);

        // Assert
        Assert.Equal([Start.AddSeconds(3), Start.AddSeconds(2)], entries.Select(entry => entry.Timestamp));
    }

    [Fact]
    public void WhenEntriesAreAdded_ThenChangeVersionAndTotalCountIncrease()
    {
        // Arrange
        var store = new RecentEventStore();
        store.Configure(2);

        // Act
        store.Add(CreateEntry(0));
        var versionAfterAdd = store.ChangeVersion;
        store.AddRange([CreateEntry(1), CreateEntry(2), CreateEntry(3)]);

        // Assert
        Assert.Equal(1, versionAfterAdd);
        Assert.Equal(2, store.ChangeVersion);
        Assert.Equal(4, store.TotalCount);
        Assert.Equal(2, store.Count);
    }

    [Fact]
    public void WhenCaptureIsActive_ThenSecondCaptureIsRefused()
    {
        // Arrange
        var store = new RecentEventStore();
        var bus = new FakeEventBus();
        using var first = store.TryStartCapture(bus);

        // Act
        var second = store.TryStartCapture(bus);

        // Assert
        Assert.NotNull(first);
        Assert.Null(second);
        Assert.Equal(1, bus.ObserverCount);
    }

    [Fact]
    public void WhenCaptureIsStopped_ThenItCompletesButNoNewCaptureStartsUntilItIsDisposed()
    {
        // Arrange
        var store = new RecentEventStore();
        var bus = new FakeEventBus();
        var first = store.TryStartCapture(bus)!;

        // Act
        first.Stop();
        var whileStopped = store.TryStartCapture(bus);
        first.Dispose();
        using var afterDispose = store.TryStartCapture(bus);

        // Assert
        Assert.Null(whileStopped);
        Assert.True(first.Reader.Completion.IsCompleted);
        Assert.NotNull(afterDispose);
        Assert.Equal(1, bus.ObserverCount);
    }

    [Fact]
    public void WhenCaptureIsDisposed_ThenANewCaptureCanStart()
    {
        // Arrange
        var store = new RecentEventStore();
        var bus = new FakeEventBus();
        var first = store.TryStartCapture(bus);

        // Act
        first!.Dispose();
        first.Dispose();
        using var second = store.TryStartCapture(bus);

        // Assert
        Assert.NotNull(second);
        Assert.Equal(1, bus.ObserverCount);
        Assert.True(first.Reader.Completion.IsCompleted);
    }

    [Fact]
    public void WhenEventIsPublishedDuringCapture_ThenItIsReadableFromTheReader()
    {
        // Arrange
        var store = new RecentEventStore();
        var bus = new FakeEventBus();
        using var capture = store.TryStartCapture(bus);
        var subjectEvent = CreateSubjectEvent();

        // Act
        bus.Publish(subjectEvent);

        // Assert
        Assert.True(capture!.Reader.TryRead(out var read));
        Assert.Same(subjectEvent.Event, read.Event);
    }

    [Fact]
    public void WhenQueueIsFull_ThenEventsAreDroppedAndCounted()
    {
        // Arrange
        var store = new RecentEventStore();
        var bus = new FakeEventBus();
        using var capture = store.TryStartCapture(bus);

        // Act
        for (var index = 0; index < RecentEventStore.QueueCapacity + 3; index++)
        {
            bus.Publish(CreateSubjectEvent());
        }

        // Assert
        Assert.Equal(3, store.DroppedCount);
        Assert.Equal(RecentEventStore.QueueCapacity, capture!.Reader.Count);
    }

    [Fact]
    public void WhenCapacityIsZero_ThenNothingIsQueued_AndWhenRaisedAgain_ThenQueueingResumes()
    {
        // Arrange
        var store = new RecentEventStore();
        var bus = new FakeEventBus();
        using var capture = store.TryStartCapture(bus);
        store.Configure(0);

        // Act
        bus.Publish(CreateSubjectEvent());
        var queuedWhileOff = capture!.Reader.Count;
        store.Configure(10);
        bus.Publish(CreateSubjectEvent());

        // Assert
        Assert.Equal(0, queuedWhileOff);
        Assert.Equal(1, capture.Reader.Count);
        Assert.Equal(0, store.DroppedCount);
    }

    [Fact]
    public void WhenCaptureIsDisposed_ThenLaterEventsAreNotQueued()
    {
        // Arrange
        var store = new RecentEventStore();
        var bus = new FakeEventBus();
        var capture = store.TryStartCapture(bus)!;
        capture.Dispose();

        // Act
        bus.Publish(CreateSubjectEvent());

        // Assert
        Assert.False(capture.Reader.TryRead(out _));
        Assert.Equal(0, store.DroppedCount);
    }

    [Fact]
    public void WhenRelayDeliversAfterDispose_ThenNoDropIsCounted()
    {
        // Arrange
        var store = new RecentEventStore();
        var bus = new FakeEventBus();
        var capture = store.TryStartCapture(bus)!;
        var observer = bus.LastObserver!;
        capture.Dispose();

        // Act
        observer.OnNext(CreateSubjectEvent());

        // Assert
        Assert.Equal(0, store.DroppedCount);
    }

    [Fact]
    public void WhenSubscribeThrows_ThenCaptureIsReleased()
    {
        // Arrange
        var store = new RecentEventStore();

        // Act & Assert
        Assert.Throws<InvalidOperationException>(() => store.TryStartCapture(new ThrowingEventBus()));
        using var capture = store.TryStartCapture(new FakeEventBus());
        Assert.NotNull(capture);
    }

    [Fact]
    public void WhenRingHasWrappedAndCapacityChanges_ThenNewestEntriesStayInOrder()
    {
        // Arrange
        var store = new RecentEventStore();
        store.Configure(3);
        for (var index = 0; index < 5; index++)
        {
            store.Add(CreateEntry(index));
        }

        // Act
        store.Configure(2);
        var reduced = store.GetEntries(null, null, null, 10).Select(entry => entry.Timestamp).ToList();
        store.Configure(5);
        var raised = store.GetEntries(null, null, null, 10).Select(entry => entry.Timestamp).ToList();

        // Assert
        Assert.Equal([Start.AddSeconds(4), Start.AddSeconds(3)], reduced);
        Assert.Equal(reduced, raised);
    }

    [Fact]
    public void WhenCapacityIsZero_ThenAddChangesNothing()
    {
        // Arrange
        var store = new RecentEventStore();
        store.Configure(0);

        // Act
        store.Add(CreateEntry(0));
        store.AddRange([CreateEntry(1)]);

        // Assert
        Assert.Equal(0, store.Count);
        Assert.Equal(0, store.TotalCount);
        Assert.Equal(0, store.ChangeVersion);
    }

    private sealed class ThrowingEventBus : IEventBus
    {
        public IDisposable Subscribe(IObserver<SubjectEvent> observer) => throw new InvalidOperationException();
    }
}
