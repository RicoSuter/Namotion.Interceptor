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
        _graph.Add("Memory", TestHistoryStore.CreateRecording());

        // Act
        var solar = AddSolar(("Energy", Integral("/Meter/Power")));
        WaitInSteps(5);
        var messageWhileLoading = solar.StatusMessage;
        var valueWhileLoading = GetValue(solar, "Energy");

        var file = new TestHistoryStore();
        _graph.Add("File", file);
        _storage.Status = StorageStatus.Connected;
        WaitInSteps(5);
        var messageWhileStarting = solar.StatusMessage;
        var valueWhileStarting = GetValue(solar, "Energy");

        file.LastSample = TestHistoryStore.CreateRecording(1000).LastSample;
        file.StartRecording();
        WaitInSteps(1);

        // Assert
        Assert.Equal("Energy: waits for a storage that has not loaded", messageWhileLoading);
        Assert.Equal("Energy: waits for a history store that is not recording", messageWhileStarting);
        Assert.Null(valueWhileLoading);
        Assert.Null(valueWhileStarting);
        Assert.Equal(ServiceStatus.Running, solar.Status);
        Assert.Null(solar.StatusMessage);
        AssertValue(1011, solar);
        Assert.DoesNotContain(changes, value => value is < 1000m);
        Assert.Contains(changes, value => value is > 1000m);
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
        Wait(1);

        // Assert
        Assert.EndsWith("; Energy: waits for a history store that fails: Broken.", messageWhileFailing);
        Assert.StartsWith("Bad: ", messageWhileFailing);
        Assert.StartsWith("Bad: ", solar.StatusMessage);
        Assert.DoesNotContain("waits", solar.StatusMessage);
        AssertValue(1002, solar);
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
        _meter.Power = 5000;
        AddSolar(("Energy", new VirtualProperty { Expression = "/Meter/Power", DataType = VirtualDataType.Number, State = new VirtualState() }));
        await AsyncTestHelpers.WaitUntilAsync(() =>
        {
            // Changed until the store, which subscribes while it starts, has one of them.
            _meter.Power++;
            return store.RecordedCount > 0;
        });
        var recorded = (double)_meter.Power.Value;
        _graph.Remove("Solar");
        await store.StopAsync(CancellationToken.None);
        _graph.Remove("History");
        _meter.Power = 3600;

        // Act
        await StartSqliteStoreAsync();
        var solar = AddSolar(("Energy", Integral("/Meter/Power")));

        // Assert: a little more than recorded, not from 0.
        await AsyncTestHelpers.WaitUntilAsync(() =>
        {
            Wait(1);
            return GetValue(solar, "Energy") is not null;
        });
        Assert.InRange((double)GetValue(solar, "Energy")!.Value, recorded, recorded + 1000);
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
        return store;
    }
}
