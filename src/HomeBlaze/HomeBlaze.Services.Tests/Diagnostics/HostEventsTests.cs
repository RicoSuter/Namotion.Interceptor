using System.Text.Json;
using System.Text.Json.Nodes;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.Abstractions.Messaging;
using HomeBlaze.Services.Diagnostics;
using HomeBlaze.Services.Lifecycle;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Lifecycle;
using Xunit;

namespace HomeBlaze.Services.Tests.Diagnostics;

public class HostEventsTests
{
    private static readonly DateTimeOffset Moment = new(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void WhenHostSystemIsCreated_ThenEventsHasDefaultConfiguration()
    {
        // Arrange
        var store = new RecentEventStore();

        // Act
        var host = CreateHost(store);

        // Assert
        Assert.Equal("Events", host.Events.Title);
        Assert.Equal(1000, host.Events.Capacity);
        Assert.Equal(0, host.Events.TotalEvents);
        Assert.Equal(0, host.Events.DroppedCount);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(501)]
    public void WhenMaxCountIsOutOfRange_ThenGetRecentEventsThrows(int maxCount)
    {
        // Arrange
        var events = CreateHost(new RecentEventStore()).Events;

        // Act & Assert
        Assert.Throws<ArgumentOutOfRangeException>(() => events.GetRecentEvents(maxCount: maxCount));
    }

    [Fact]
    public async Task WhenHostSystemRuns_ThenPublishedEventIsReturnedByGetRecentEvents()
    {
        // Arrange
        var store = new RecentEventStore();
        var bus = new FakeEventBus();
        var source = new ConverterSource();
        var resolver = new FakePathResolver { [source] = "/Hall/Button" };
        var host = CreateHost(store, bus, resolver);

        await host.StartAsync(CancellationToken.None);
        try
        {
            await AsyncTestHelpers.WaitUntilAsync(() => bus.ObserverCount == 1, message: "The capture did not subscribe");

            // Act
            bus.Publish(new SubjectEvent(source, new ConverterEvent(Moment, "Release", 2)));
            await AsyncTestHelpers.WaitUntilAsync(() => host.Events.GetRecentEvents().Count == 1, message: "The event was not kept");
        }
        finally
        {
            await host.StopAsync(CancellationToken.None);
        }

        // Assert
        var entry = Assert.Single(host.Events.GetRecentEvents());
        Assert.Equal("/Hall/Button", entry.SubjectPath);
        Assert.Equal(nameof(ConverterEvent), entry.EventType);
        Assert.Equal(nameof(ConverterSource), entry.SubjectType);
        Assert.Equal(Moment, entry.Timestamp);
        Assert.Equal(2, entry.Payload.GetProperty("pressCount").GetInt32());
    }

    [Fact]
    public async Task WhenHostSystemStops_ThenCaptureEndsAndAnotherHostSystemCanCapture()
    {
        // Arrange
        var store = new RecentEventStore();
        var bus = new FakeEventBus();
        var source = new ConverterSource();
        var resolver = new FakePathResolver { [source] = "/Hall/Button" };
        var first = CreateHost(store, bus, resolver);
        var second = CreateHost(store, bus, resolver);

        await first.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => bus.ObserverCount == 1, message: "The first capture did not subscribe");

        // Act
        await first.StopAsync(CancellationToken.None);
        var observerCountAfterStop = bus.ObserverCount;
        await second.StartAsync(CancellationToken.None);
        try
        {
            await AsyncTestHelpers.WaitUntilAsync(() => bus.ObserverCount == 1, message: "The second capture did not subscribe");
            bus.Publish(new SubjectEvent(source, new ConverterEvent(Moment, "Release", 1)));
            await AsyncTestHelpers.WaitUntilAsync(() => second.Events.GetRecentEvents().Count == 1, message: "The event was not kept");
        }
        finally
        {
            await second.StopAsync(CancellationToken.None);
        }

        // Assert
        Assert.Equal(0, observerCountAfterStop);
        Assert.Equal(ServiceStatus.Stopped, first.Status);
        Assert.Equal(0, bus.ObserverCount);
    }

    [Fact]
    public async Task WhenAnotherHostSystemStartsWhileTheStoppingOneStillAddsABatch_ThenItDoesNotCapture()
    {
        // Arrange
        var store = new RecentEventStore();
        var bus = new FakeEventBus();
        var source = new ConverterSource();
        var blockingResolver = new BlockingPathResolver();
        var logStore = new RecentLogStore();
        using var loggerProvider = new RecentLogLoggerProvider(logStore);
        var first = CreateHost(store, bus, blockingResolver);
        var second = CreateHost(store, bus, new FakePathResolver(), loggerProvider.CreateLogger("HostSystem"));

        await first.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => bus.ObserverCount == 1, message: "The first capture did not subscribe");
        // Running only once the first host waits for events: an event before that blocks its start, and so its stop too.
        await AsyncTestHelpers.WaitUntilAsync(() => first.Status == ServiceStatus.Running, message: "The first Host system did not run");
        bus.Publish(new SubjectEvent(source, new ConverterEvent(Moment, "Release", 1)));
        await blockingResolver.Entered.Task.WaitAsync(TestTimeouts.Default);

        // Act
        var stopping = first.StopAsync(CancellationToken.None);
        int observerCountWhileDraining;
        try
        {
            await AsyncTestHelpers.WaitUntilAsync(() => bus.ObserverCount == 0, message: "The first capture did not unsubscribe");
            await second.StartAsync(CancellationToken.None);
            await AsyncTestHelpers.WaitUntilAsync(() => second.Status == ServiceStatus.Running, message: "The second Host system did not run");
            observerCountWhileDraining = bus.ObserverCount;
        }
        finally
        {
            blockingResolver.Gate.SetResult();
            await stopping;
            await second.StopAsync(CancellationToken.None);
        }

        // Assert
        Assert.Equal(0, observerCountWhileDraining);
        Assert.Equal(1, store.TotalCount);
        Assert.Single(logStore.GetEntries(LogLevel.Warning, null, "Another Host system keeps the recent events", null, 10));
    }

    [Fact]
    public async Task WhenTwoHostSystemsRun_ThenOnlyTheFirstCaptures()
    {
        // Arrange
        var store = new RecentEventStore();
        var bus = new FakeEventBus();
        var source = new ConverterSource();
        var resolver = new FakePathResolver { [source] = "/Hall/Button" };
        var logStore = new RecentLogStore();
        using var loggerProvider = new RecentLogLoggerProvider(logStore);
        var first = CreateHost(store, bus, resolver);
        var second = CreateHost(store, bus, resolver, loggerProvider.CreateLogger("HostSystem"));

        await first.StartAsync(CancellationToken.None);
        try
        {
            await AsyncTestHelpers.WaitUntilAsync(() => bus.ObserverCount == 1, message: "The first capture did not subscribe");
            await second.StartAsync(CancellationToken.None);
            try
            {
                await AsyncTestHelpers.WaitUntilAsync(() => second.Status == ServiceStatus.Running, message: "The second Host system did not run");
                Assert.Equal(1, bus.ObserverCount);

                // Act
                bus.Publish(new SubjectEvent(source, new ConverterEvent(Moment, "Release", 1)));
                bus.Publish(new SubjectEvent(source, new ConverterEvent(Moment, "Release", 2)));
                await AsyncTestHelpers.WaitUntilAsync(() => store.TotalCount == 2, message: "The events were not kept");
            }
            finally
            {
                await second.StopAsync(CancellationToken.None);
            }
        }
        finally
        {
            await first.StopAsync(CancellationToken.None);
        }

        // Assert
        Assert.Equal(2, first.Events.GetRecentEvents().Count);
        Assert.Equal(2, store.TotalCount);
        Assert.Single(logStore.GetEntries(LogLevel.Warning, null, "Another Host system keeps the recent events", null, 10));
    }

    [Fact]
    public async Task WhenResolvingTheSourcePathFails_ThenTheEventIsKeptWithoutPathAndCapturingContinues()
    {
        // Arrange
        var store = new RecentEventStore();
        var bus = new FakeEventBus();
        var source = new ConverterSource();
        var brokenSource = new ConverterSource();
        var resolver = new FakePathResolver { [source] = "/Hall/Button" };
        resolver.BrokenSubjects.Add(brokenSource);
        var host = CreateHost(store, bus, resolver);

        await host.StartAsync(CancellationToken.None);
        try
        {
            await AsyncTestHelpers.WaitUntilAsync(() => bus.ObserverCount == 1, message: "The capture did not subscribe");

            // Act
            bus.Publish(new SubjectEvent(brokenSource, new ConverterEvent(Moment, "Broken", 1)));
            bus.Publish(new SubjectEvent(source, new ConverterEvent(Moment, "Release", 2)));
            await AsyncTestHelpers.WaitUntilAsync(() => store.TotalCount == 2, message: "The events were not kept");
        }
        finally
        {
            await host.StopAsync(CancellationToken.None);
        }

        // Assert
        var entries = host.Events.GetRecentEvents();
        Assert.Equal("/Hall/Button", entries[0].SubjectPath);
        Assert.Null(entries[1].SubjectPath);
        Assert.Equal(ServiceStatus.Stopped, host.Status);
    }

    [Fact]
    public async Task WhenTheSameHostSystemIsStartedAgain_ThenItCapturesAgain()
    {
        // Arrange
        var store = new RecentEventStore();
        var bus = new FakeEventBus();
        var source = new ConverterSource();
        var resolver = new FakePathResolver { [source] = "/Hall/Button" };
        var host = CreateHost(store, bus, resolver);

        await host.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => bus.ObserverCount == 1, message: "The first run did not subscribe");
        await host.StopAsync(CancellationToken.None);
        var observerCountAfterStop = bus.ObserverCount;

        // Act
        await host.StartAsync(CancellationToken.None);
        try
        {
            await AsyncTestHelpers.WaitUntilAsync(() => bus.ObserverCount == 1, message: "The second run did not subscribe");
            bus.Publish(new SubjectEvent(source, new ConverterEvent(Moment, "Release", 1)));
            await AsyncTestHelpers.WaitUntilAsync(() => host.Events.GetRecentEvents().Count == 1, message: "The event was not kept");
        }
        finally
        {
            await host.StopAsync(CancellationToken.None);
        }

        // Assert
        Assert.Equal(0, observerCountAfterStop);
        Assert.Equal("/Hall/Button", Assert.Single(host.Events.GetRecentEvents()).SubjectPath);
    }

    [Fact]
    public async Task WhenStartingTheCaptureFails_ThenTheHostSystemRunsWithoutCapturing()
    {
        // Arrange
        var logStore = new RecentLogStore();
        using var loggerProvider = new RecentLogLoggerProvider(logStore);
        var store = new RecentEventStore();
        var host = CreateHost(store, new ThrowingEventBus(), new FakePathResolver(), loggerProvider.CreateLogger("HostSystem"));

        // Act
        await host.StartAsync(CancellationToken.None);
        try
        {
            await AsyncTestHelpers.WaitUntilAsync(() => host.Status == ServiceStatus.Running, message: "The Host system did not run");
        }
        finally
        {
            await host.StopAsync(CancellationToken.None);
        }

        // Assert
        Assert.Single(logStore.GetEntries(LogLevel.Warning, null, "recent events", null, 10));
        using var capture = store.TryStartCapture(new FakeEventBus());
        Assert.NotNull(capture);
    }

    [Fact]
    public async Task WhenConfigurationReloadReplacesEvents_ThenTheNewCapacityApplies_AndTheReplacedInstanceNoLongerConfigures()
    {
        // Arrange
        var store = new RecentEventStore();
        var serializer = CreateSerializer(store);
        var source = CreateHost(store);
        source.Events.Capacity = 5;
        var target = CreateHost(store);
        _ = new TestHostConfigurationWriter(CreateRegistryContext()) { Host = target };
        var replaced = target.Events;
        replaced.Capacity = 9;

        // Act
        var json = serializer.Serialize(source);
        serializer.UpdateConfiguration(target, json);
        await target.ApplyConfigurationAsync(CancellationToken.None);
        await replaced.ApplyConfigurationAsync(CancellationToken.None);

        // Assert
        Assert.Contains("\"events\"", json);
        Assert.NotSame(replaced, target.Events);
        Assert.Equal(5, target.Events.Capacity);
        Assert.Equal(5, store.Capacity);
    }

    [Fact]
    public void WhenConfigurationReloadSetsEventsToNull_ThenTheCurrentEventsIsKept()
    {
        // Arrange
        var store = new RecentEventStore();
        var serializer = CreateSerializer(store);
        var target = CreateHost(store);
        _ = new TestHostConfigurationWriter(CreateRegistryContext()) { Host = target };
        var events = target.Events;
        var configuration = JsonNode.Parse(serializer.Serialize(CreateHost(store)))!.AsObject();
        configuration["events"] = null;
        var json = configuration.ToJsonString();

        // Act
        serializer.UpdateConfiguration(target, json);

        // Assert
        Assert.Same(events, target.Events);
    }

    [Fact]
    public async Task WhenReplacedEventsAppliesItsConfiguration_ThenTheStoreKeepsTheCurrentConfiguration()
    {
        // Arrange
        var store = new RecentEventStore();
        var host = CreateHost(store);
        var replaced = host.Events;
        replaced.Capacity = 5;
        host.Events = new HostEvents(store) { Capacity = 7 };
        await host.ApplyConfigurationAsync(CancellationToken.None);

        // Act
        await replaced.ApplyConfigurationAsync(CancellationToken.None);

        // Assert
        Assert.Equal(7, store.Capacity);
    }

    [Fact]
    public async Task WhenPolled_ThenCountersReportTheStore()
    {
        // Arrange
        var store = new RecentEventStore();
        var host = CreateHost(store);
        host.Events.Capacity = 2;
        store.AddRange([CreateEntry(), CreateEntry(), CreateEntry()]);
        store.CountDropped();

        // Act
        await host.StartAsync(CancellationToken.None);
        try
        {
            await AsyncTestHelpers.WaitUntilAsync(() => host.Events.TotalEvents == 3, message: "Events were not updated");
        }
        finally
        {
            await host.StopAsync(CancellationToken.None);
        }

        // Assert
        Assert.Equal(2, store.Capacity);
        Assert.Equal(2, host.Events.EntryCount);
        Assert.Equal(1, host.Events.DroppedCount);
    }

    [Fact]
    public void WhenEntryIsKept_ThenHostEventsChangeVersionIncreases()
    {
        // Arrange
        var store = new RecentEventStore();
        var events = new HostEvents(store);
        var changeVersion = events.ChangeVersion;

        // Act
        store.Add(CreateEntry());

        // Assert
        Assert.True(events.ChangeVersion > changeVersion);
    }

    [Fact]
    public void WhenEntryIsKept_ThenCurrentEntryCountIncreasesBeforeEntryCountIsRefreshed()
    {
        // Arrange
        var store = new RecentEventStore();
        var events = new HostEvents(store);

        // Act
        store.Add(CreateEntry());

        // Assert
        Assert.Equal(1, events.CurrentEntryCount);
        Assert.Equal(0, events.EntryCount);
    }

    [Fact]
    public void WhenEventIsDropped_ThenCurrentDroppedCountIncreasesBeforeDroppedCountIsRefreshed()
    {
        // Arrange
        var store = new RecentEventStore();
        var events = new HostEvents(store);
        var droppedCount = store.DroppedCount;

        // Act
        store.CountDropped();

        // Assert
        Assert.Equal(droppedCount + 1, events.CurrentDroppedCount);
        Assert.Equal(droppedCount, events.DroppedCount);
    }

    private static RecentEventEntry CreateEntry() =>
        new(Moment, "/Hall/Button", nameof(ConverterSource), nameof(ConverterEvent), JsonDocument.Parse("{}").RootElement.Clone());

    private static HostSystem CreateHost(
        RecentEventStore store,
        IEventBus? eventBus = null,
        ISubjectPathResolver? pathResolver = null,
        ILogger? logger = null)
    {
        return new HostSystem(null, () => { }, logger ?? NullLogger.Instance, new RecentLogStore(), store, eventBus, pathResolver)
        {
            PollingInterval = TimeSpan.FromHours(1)
        };
    }

    private static ConfigurableSubjectSerializer CreateSerializer(RecentEventStore store)
    {
        var typeProvider = new TypeProvider();
        typeProvider.AddTypes([typeof(HostSystem), typeof(HostLogs), typeof(HostEvents)]);
        var services = new ServiceCollection();
        services.AddSingleton(new RecentLogStore());
        services.AddSingleton(store);
        return new ConfigurableSubjectSerializer(typeProvider, services.BuildServiceProvider());
    }

    // The serializer finds the configuration properties of a registered subject by their attributes in the registry.
    private static IInterceptorSubjectContext CreateRegistryContext() =>
        InterceptorSubjectContext.Create()
            .WithFullPropertyTracking()
            .WithParents()
            .WithRegistry()
            .WithLifecycle()
            .WithService<IPropertyLifecycleHandler>(
                () => new PropertyAttributeInitializer(),
                handler => handler is PropertyAttributeInitializer);

    private sealed class FakeEventBus : IEventBus
    {
        private readonly Lock _lock = new();
        private readonly List<IObserver<SubjectEvent>> _observers = [];

        public int ObserverCount
        {
            get
            {
                lock (_lock)
                {
                    return _observers.Count;
                }
            }
        }

        public IDisposable Subscribe(IObserver<SubjectEvent> observer)
        {
            lock (_lock)
            {
                _observers.Add(observer);
            }

            return new Subscription(this, observer);
        }

        public void Publish(SubjectEvent subjectEvent)
        {
            IObserver<SubjectEvent>[] observers;
            lock (_lock)
            {
                observers = _observers.ToArray();
            }

            foreach (var observer in observers)
            {
                observer.OnNext(subjectEvent);
            }
        }

        private sealed class Subscription(FakeEventBus bus, IObserver<SubjectEvent> observer) : IDisposable
        {
            public void Dispose()
            {
                lock (bus._lock)
                {
                    bus._observers.Remove(observer);
                }
            }
        }
    }

    private sealed class ThrowingEventBus : IEventBus
    {
        public IDisposable Subscribe(IObserver<SubjectEvent> observer) => throw new InvalidOperationException("Subscribe failed");
    }

    /// <summary>Blocks the first path lookup until <see cref="Gate"/> completes.</summary>
    private sealed class BlockingPathResolver : ISubjectPathResolver
    {
        private int _isEntered;

        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Gate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public string? GetPath(IInterceptorSubject subject, PathStyle style)
        {
            if (Interlocked.Exchange(ref _isEntered, 1) == 0)
            {
                Entered.SetResult();
                Gate.Task.Wait();
            }

            return null;
        }

        public IReadOnlyList<string> GetPaths(IInterceptorSubject subject, PathStyle style) => throw new NotSupportedException();

        public IInterceptorSubject? ResolveSubject(string path, PathStyle style, IInterceptorSubject? relativeTo = null) =>
            throw new NotSupportedException();
    }

    private sealed class FakePathResolver : Dictionary<IInterceptorSubject, string>, ISubjectPathResolver
    {
        public HashSet<IInterceptorSubject> BrokenSubjects { get; } = [];

        public string? GetPath(IInterceptorSubject subject, PathStyle style)
        {
            if (BrokenSubjects.Contains(subject))
            {
                throw new InvalidOperationException("Path resolution failed");
            }

            return style == PathStyle.Canonical && TryGetValue(subject, out var path) ? path : null;
        }

        public IReadOnlyList<string> GetPaths(IInterceptorSubject subject, PathStyle style) => throw new NotSupportedException();

        public IInterceptorSubject? ResolveSubject(string path, PathStyle style, IInterceptorSubject? relativeTo = null) =>
            throw new NotSupportedException();
    }
}
