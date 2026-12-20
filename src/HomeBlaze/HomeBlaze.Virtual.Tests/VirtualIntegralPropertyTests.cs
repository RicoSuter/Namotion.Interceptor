using System.Collections.Concurrent;
using System.Reactive.Concurrency;
using HomeBlaze.Abstractions;
using HomeBlaze.History.Sqlite;
using HomeBlaze.Storage.Abstractions;
using HomeBlaze.Virtual.Model;
using HomeBlaze.Virtual.Tests.Testing;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Change;

namespace HomeBlaze.Virtual.Tests;

public sealed class VirtualIntegralPropertyTests : IDisposable
{
    private readonly VirtualTestGraph _graph = new();
    private readonly TestMeter _meter = new() { Power = 3600 };
    private readonly TestStorage _storage = new() { Status = StorageStatus.Connected };
    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), "hb-virtual-integral-" + Guid.NewGuid().ToString("N"));

    public VirtualIntegralPropertyTests()
    {
        _graph.Add("Meter", _meter);
        _graph.Add("Storage", _storage);
    }

    public void Dispose()
    {
        if (Directory.Exists(_databasePath))
        {
            Directory.Delete(_databasePath, recursive: true);
        }
    }

    private static VirtualProperty Integral(string text) => new()
    {
        Integral = text,
        DataType = VirtualDataType.Number,
        State = new VirtualState { IsCumulative = true }
    };

    private VirtualSubject AddSolar(params (string Name, VirtualProperty Property)[] entries)
    {
        var solar = _graph.CreateVirtualSubject(entries.ToDictionary(entry => entry.Name, entry => entry.Property));
        _graph.Add("Solar", solar);
        return solar;
    }

    private void Wait(double seconds) => _graph.TimeProvider.Advance(TimeSpan.FromSeconds(seconds));

    // In steps, as a pause of more than 30 seconds is not counted.
    private void WaitInSteps(int seconds)
    {
        for (var second = 0; second < seconds; second++)
        {
            Wait(1);
        }
    }

    private static decimal? GetValue(IInterceptorSubject subject, string name) =>
        (decimal?)subject.TryGetRegisteredSubject()!.TryGetProperty(name)!.GetValue();

    private static void AssertValue(double expected, IInterceptorSubject subject, string name = "Energy")
    {
        var value = GetValue(subject, name);
        Assert.NotNull(value);
        Assert.Equal(expected, (double)value.Value, 0.0001);
    }

    [Fact]
    public void WhenTheSourceChangesBetweenTicks_ThenEachValueCountsForAsLongAsItHeld()
    {
        // Arrange
        _graph.Add("History", TestHistoryStore.CreateRecording());
        var solar = AddSolar(("Energy", Integral("/Meter/Power")));
        Wait(1);

        // Act: 1 + 3 s at 3600, 5 s at 7200, 1 s at 0.
        Wait(3);
        _meter.Power = 7200;
        Wait(5);
        _meter.Power = 0;
        Wait(2);

        // Assert
        AssertValue(14, solar);
    }

    [Fact]
    public void WhenTheSourceStaysTheSame_ThenItIsAddedUpEveryTenSeconds()
    {
        // Arrange
        _graph.Add("History", TestHistoryStore.CreateRecording());
        var solar = AddSolar(("Energy", Integral("/Meter/Power")));
        Wait(1);

        // Act
        Wait(9);
        var valueBeforeTheTick = GetValue(solar, "Energy");
        Wait(1);

        // Assert
        Assert.Equal(1m, valueBeforeTheTick);
        AssertValue(11, solar);
    }

    [Fact]
    public void WhenTheHistoryIsNotReady_ThenThereIsNoValueAndTheStatusSaysWhy()
    {
        // Arrange: a store that knows nothing is ready first, as the one in memory after a restart.
        var changes = new ConcurrentQueue<object?>();
        using var subscription = _graph.Context.GetPropertyChangeObservable(ImmediateScheduler.Instance).Subscribe(change =>
        {
            if (change.Property.Name == "Energy" && ReferenceEquals(change.Property.Subject, _graph.Root.Children.GetValueOrDefault("Solar")))
            {
                changes.Enqueue(change.GetNewValue<object?>());
            }
        });
        _storage.Status = StorageStatus.Initializing;
        _graph.Add("Memory", TestHistoryStore.CreateRecording(isPersistent: false));

        // Act
        var solar = AddSolar(("Energy", Integral("/Meter/Power")));
        WaitInSteps(5);
        var messageWhileLoading = solar.StatusMessage;
        var valueWhileLoading = GetValue(solar, "Energy");

        var file = new TestHistoryStore();
        _graph.Add("File", file);
        _storage.Status = StorageStatus.Connected;
        WaitInSteps(10);
        var messageWhileStarting = solar.StatusMessage;
        var valueWhileStarting = GetValue(solar, "Energy");

        file.LastSample = TestHistoryStore.CreateRecording(1000).LastSample;
        file.IsRunning = true;
        WaitInSteps(10);

        // Assert
        Assert.Equal("Energy: waits for a storage that has not loaded", messageWhileLoading);
        Assert.Equal("Energy: waits for a history store that fails: The history store is not running.", messageWhileStarting);
        Assert.Null(valueWhileLoading);
        Assert.Null(valueWhileStarting);
        Assert.Equal(ServiceStatus.Running, solar.Status);
        Assert.Null(solar.StatusMessage);
        AssertValue(1021, solar);
        Assert.DoesNotContain(changes, value => value is < 1000m);
        Assert.Contains(changes, value => value is > 1000m);
    }

    [Fact]
    public void WhenAttachedAgainWithoutARegistry_ThenTheStatusNoLongerSaysWhatTheIntegralWaitedFor()
    {
        // Arrange
        _storage.Status = StorageStatus.Initializing;
        var solar = AddSolar(("Energy", Integral("/Meter/Power")));
        Wait(1);
        var messageWhileWaiting = solar.StatusMessage;
        _graph.Remove("Solar");
        var contextWithoutRegistry = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithLifecycle();
        var root = new TestRoot(contextWithoutRegistry);

        // Act
        root.Children = new Dictionary<string, IInterceptorSubject> { ["Solar"] = solar };

        // Assert
        Assert.Equal("Energy: waits for a storage that has not loaded", messageWhileWaiting);
        Assert.Equal("The virtual subject needs a context with a registry.", solar.StatusMessage);
    }

    [Fact]
    public void WhenAHistoryStoreFails_ThenTheStatusSaysSoAndItIsTriedAgain()
    {
        // Arrange
        var store = TestHistoryStore.CreateRecording(1000);
        store.Failure = new InvalidOperationException("Broken.");
        _graph.Add("History", store);
        var solar = AddSolar(("Energy", Integral("/Meter/Power")), ("Bad", new VirtualProperty()));

        // Act
        Wait(1);
        var messageWhileFailing = solar.StatusMessage;
        store.Failure = null;
        Wait(10);

        // Assert
        Assert.EndsWith("; Energy: waits for a history store that fails: Broken.", messageWhileFailing);
        Assert.StartsWith("Bad: ", messageWhileFailing);
        Assert.StartsWith("Bad: ", solar.StatusMessage);
        Assert.DoesNotContain("waits", solar.StatusMessage);
        AssertValue(1011, solar);
    }

    [Fact]
    public void WhenTheIntegralIsInANestedSubject_ThenItContinuesFromItsOwnPath()
    {
        // Arrange
        var store = TestHistoryStore.CreateRecording(1000);
        _graph.Add("History", store);

        // Act
        var solar = AddSolar(("Pv", new VirtualProperty
        {
            Properties = new Dictionary<string, VirtualProperty>
            {
                ["Power"] = new() { Expression = "/Meter/Power * 2", DataType = VirtualDataType.Number },
                ["Energy"] = Integral("Power")
            }
        }));
        Wait(1);

        // Assert
        var node = (IInterceptorSubject)solar.TryGetRegisteredSubject()!.TryGetProperty("Pv")!.GetValue()!;
        Assert.Equal("/Solar/Pv/Energy", store.RequestedPath);
        AssertValue(1002, node);
    }

    [Fact]
    public void WhenAnExpressionReadsTheIntegral_ThenItFollowsIt()
    {
        // Arrange
        _graph.Add("History", TestHistoryStore.CreateRecording(1000));

        // Act
        var solar = AddSolar(("Energy", Integral("/Meter/Power")), ("Kilo", new VirtualProperty { Expression = "Energy / 1000", DataType = VirtualDataType.Number }));
        Wait(1);

        // Assert
        AssertValue(1.001, solar, "Kilo");
    }

    [Fact]
    public void WhenTheSubjectIsRemovedAndAddedAgain_ThenItCountsOnceAndNotTheTimeInBetween()
    {
        // Arrange
        var store = TestHistoryStore.CreateRecording();
        _graph.Add("History", store);
        var solar = AddSolar(("Energy", Integral("/Meter/Power")));
        Wait(1);

        // Act
        _graph.Remove("Solar");
        Wait(20);
        _meter.Power = 7200;
        store.LastSample = TestHistoryStore.CreateRecording(500).LastSample;
        _graph.Add("Solar", solar);
        Wait(1);
        _meter.Power = 3600;
        Wait(10);

        // Assert
        AssertValue(512, solar);
    }

    [Fact]
    public async Task WhenAnExpressionBecomesAnIntegral_ThenItContinuesFromTheRecordedValueAfterARestart()
    {
        // Arrange
        var store = await StartSqliteStoreAsync();
        AddSolar(("Energy", new VirtualProperty { Expression = "/Meter/Power", DataType = VirtualDataType.Number, State = new VirtualState() }));
        _meter.Power = 5000;
        await WaitUntilRecordedAsync(store, "/Solar/Energy", 5000);
        _graph.Remove("Solar");
        await store.StopAsync(CancellationToken.None);
        _graph.Remove("History");
        _meter.Power = 3600;

        // Act
        store = await StartSqliteStoreAsync();
        var solar = AddSolar(("Energy", Integral("/Meter/Power")));
        await WaitUntilRestoredAsync(solar);

        // Assert
        AssertValue(5001, solar);
        await store.StopAsync(CancellationToken.None);
    }

    private static async Task WaitUntilRecordedAsync(SqliteHistoryStoreSubject store, string path, double value)
    {
        var deadline = DateTime.UtcNow + TestTimeouts.Default;
        while ((await store.GetLastRecordedNumberAsync(path, CancellationToken.None))?.Number is not { } number || Math.Abs(number - value) > 0.0001)
        {
            Assert.True(DateTime.UtcNow < deadline, $"The store did not record {value} at {path}");
            await Task.Yield();
        }
    }

    // One tick, which restores on another thread when the store answers later.
    private async Task WaitUntilRestoredAsync(VirtualSubject subject)
    {
        Wait(1);
        await AsyncTestHelpers.WaitUntilAsync(() => GetValue(subject, "Energy") is not null);
    }

    private async Task<SqliteHistoryStoreSubject> StartSqliteStoreAsync()
    {
        var store = new SqliteHistoryStoreSubject(NullLogger<SqliteHistoryStoreSubject>.Instance)
        {
            DatabasePath = _databasePath,
            BufferTimeMilliseconds = 10,
            FlushIntervalSeconds = 1
        };
        _graph.Add("History", store);
        await store.StartAsync(CancellationToken.None);

        // It records from then on.
        await AsyncTestHelpers.WaitUntilAsync(() => !store.CoverageRanges.IsEmpty);
        return store;
    }

    [Fact]
    public async Task WhenAnObserverOfOneIntegralThrows_ThenTheOthersStillCount()
    {
        // Arrange
        _graph.Add("History", TestHistoryStore.CreateRecording());
        var solar = AddSolar(("First", Integral("/Meter/Power")), ("Second", Integral("/Meter/Power")));
        var first = solar.TryGetRegisteredSubject()!.TryGetProperty("First")!.Reference;
        using var subscription = first.SubscribeInline((in SubjectPropertyChange _) => throw new InvalidOperationException("Broken observer."));

        // Act
        Wait(1);
        await Task.Yield();

        // Assert
        AssertValue(1, solar, "Second");
    }

    [Fact]
    public async Task WhenEveryReadOfTheSourceGivesAnotherValue_ThenAddingTheSubjectFinishes()
    {
        // Arrange
        _graph.Add("History", TestHistoryStore.CreateRecording());
        _graph.Add("Counter", new TestReadCounter());

        // Act
        var add = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() => AddSolar(("Energy", Integral("/Counter/Reads"))));

        // Assert
        Assert.Same(add, await Task.WhenAny(add, Task.Delay(TestTimeouts.Default)));
    }

    [Fact]
    public async Task WhenAHistoryStoreIsSlow_ThenTheTimeItTakesIsCounted()
    {
        // Arrange
        var store = TestHistoryStore.CreateRecording(1000);
        store.Delay = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _graph.Add("History", store);
        var solar = AddSolar(("Energy", Integral("/Meter/Power")));

        // Act
        WaitInSteps(60);
        store.Delay.SetResult();
        await AsyncTestHelpers.WaitUntilAsync(() => GetValue(solar, "Energy") is not null);

        // Assert
        AssertValue(1051, solar);
    }

    [Fact]
    public async Task WhenTheFolderOfTheSubjectIsRenamedWhileItCounts_ThenAnEditContinuesFromTheSum()
    {
        // Arrange: history finds a move by the instance, at the next value it records.
        var store = await StartSqliteStoreAsync();
        var solar = AddSolar(("Energy", Integral("/Meter/Power")));
        await WaitUntilRestoredAsync(solar);
        WaitInSteps(60);
        await WaitUntilRecordedAsync(store, "/Solar/Energy", (double)GetValue(solar, "Energy")!.Value);
        _graph.Rename("Solar", "Pv");
        WaitInSteps(60);
        var sum = (double)GetValue(solar, "Energy")!.Value;
        await WaitUntilRecordedAsync(store, "/Pv/Energy", sum);

        // Act: an edit creates the subject again at its path.
        var edited = _graph.CreateVirtualSubject(new Dictionary<string, VirtualProperty> { ["Energy"] = Integral("/Meter/Power") });
        _graph.Add("Pv", edited);
        await WaitUntilRestoredAsync(edited);

        // Assert
        Assert.True(sum > 60);
        Assert.Equal(sum + 1, (double)GetValue(edited, "Energy")!.Value, 0.0001);
        await store.StopAsync(CancellationToken.None);
    }
}
