using System.Collections.Concurrent;
using System.Net;
using System.Reactive.Concurrency;
using HomeBlaze.Abstractions;
using HomeBlaze.Virtual.Model;
using HomeBlaze.Virtual.Tests.Testing;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;

namespace HomeBlaze.Virtual.Tests;

public class HttpSubjectTests
{
    private const string MeterUrl = "http://meter.local/status?token=secret";
    private const string ModemUrl = "http://modem.local/status";
    private const string NotANumber = "The text is not a number. Only digits, a sign, a decimal point and an exponent are accepted.";

    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(30);

    private static readonly HttpSource Meter = new() { Url = MeterUrl };
    private static readonly HttpSource Modem = new() { Url = ModemUrl };

    private readonly VirtualTestGraph _graph = new();
    private readonly TestHttpHandler _handler = new();
    private readonly RecordingLogger<HttpSubject> _logger = new();

    public HttpSubjectTests()
    {
        _handler.Answer(MeterUrl, """{"power":1}""");
        _handler.Answer(ModemUrl, """{"channels":57}""");
    }

    private static VirtualProperty Json(string query, string source) => new() { Json = query, Source = source, DataType = VirtualDataType.Number };

    private static VirtualProperty Expression(string text) => new() { Expression = text, DataType = VirtualDataType.Number };

    private static Dictionary<string, HttpSource> Sources(params (string Name, HttpSource Source)[] sources) =>
        sources.ToDictionary(source => source.Name, source => source.Source);

    private HttpSubject AddDevice(IReadOnlyDictionary<string, HttpSource>? sources, params (string Name, VirtualProperty Property)[] entries)
    {
        var device = _graph.CreateHttpSubject(_handler, sources, entries.ToDictionary(entry => entry.Name, entry => entry.Property), _logger);
        _graph.Add("Device", device);
        return device;
    }

    private HttpSubject AddMeterAndModem() =>
        AddDevice(Sources(("Meter", Meter), ("Modem", Modem)), ("Power", Json("$.power", "Meter")), ("Channels", Json("$.channels", "Modem")));

    // Waits until that many reads were kept, published and shown in the status, and the timers for the next ones exist. The
    // timeout of a request waits for a shorter time than any source of these tests.
    private Task WaitForReadsAsync(int count) => AsyncTestHelpers.WaitUntilAsync(
        () => CountReads() >= count, () => $"Expected {count} reads but there were {CountReads()}.", pollInterval: TimeSpan.FromMilliseconds(5));

    private int CountReads() => _graph.TimeProvider.DueTimes.Count(dueTime => dueTime > TimeSpan.FromSeconds(10));

    private Task WaitForRequestsAsync(string url, int count) =>
        AsyncTestHelpers.WaitUntilAsync(() => _handler.GetRequestCount(url) == count, pollInterval: TimeSpan.FromMilliseconds(5));

    // Returns whether the action ended in time.
    private static bool RunFromAnotherThread(Action action) =>
        DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(action).Wait(TestTimeouts.Default);

    private static void AssertStatus(HttpSubject device, ServiceStatus status, bool isConnected, string? message, string iconColor) =>
        Assert.Equal((status, isConnected, message, iconColor), (device.Status, device.IsConnected, device.StatusMessage, device.IconColor));

    private static void AssertStopped(HttpSubject device) => AssertStatus(device, ServiceStatus.Stopped, false, null, "Default");

    private static Task AssertStaysFalseAsync(Func<bool> condition) => Assert.ThrowsAsync<TimeoutException>(
        () => AsyncTestHelpers.WaitUntilAsync(condition, TimeSpan.FromMilliseconds(200), TimeSpan.FromMilliseconds(5)));

    [Fact]
    public async Task WhenAnEntryIsNotValid_ThenTheStatusIsErrorAndTheOtherEntriesAreRead()
    {
        // Act
        var device = AddDevice(Sources(("Meter", Meter)), ("Bad", new VirtualProperty()), ("Power", Json("$.power", "Meter")));
        await WaitForReadsAsync(1);

        // Assert
        AssertStatus(device, ServiceStatus.Error, true, "Bad: An entry has exactly one of expression, path, json or properties.", "Error");
        Assert.Equal(1m, _graph.Read("/Device/Power"));
    }

    [Fact]
    public async Task WhenASourceIsNotValid_ThenTheStatusNamesItOnceAndTheOtherSourceIsRead()
    {
        // Act
        var device = AddDevice(
            Sources(("Meter", Meter), ("Broken", new HttpSource { Url = "ftp://secret.local" })),
            ("Power", Json("$.power", "Meter")), ("Other", Json("$.power", "Broken")));
        await WaitForReadsAsync(1);

        // Assert
        const string message = "Source Broken: The URL must be an absolute http or https URL.";
        AssertStatus(device, ServiceStatus.Error, true, message, "Error");
        Assert.Equal(1m, _graph.Read("/Device/Power"));
        Assert.Null(_graph.Read("/Device/Other"));
        Assert.Equal($"Not all sources of /Device are read: {message}", Assert.Single(_logger.Warnings));
    }

    [Fact]
    public async Task WhenNoSourceIsValid_ThenTheStatusIsErrorAndNothingIsRead()
    {
        // Act
        var device = AddDevice(Sources(("Meter", Meter with { Interval = TimeSpan.Zero })), ("Power", Json("$.power", "Meter")));

        // Assert
        AssertStatus(device, ServiceStatus.Error, false, "Source Meter: The interval must be at least 1 second.", "Error");
        await AssertStaysFalseAsync(() => _handler.GetRequestCount(MeterUrl) > 0);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhenThereIsNoSource_ThenTheStatusIsStopped(bool hasSources)
    {
        // Act
        var device = AddDevice(hasSources ? Sources() : null, ("One", Expression("1")));

        // Assert
        AssertStatus(device, ServiceStatus.Stopped, false, "No source configured", "Default");
        Assert.Equal(1m, _graph.Read("/Device/One"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhenAJsonEntryHasNoSourceToRead_ThenTheStatusSaysThatTheSourceIsMissing(bool hasSources)
    {
        // Act
        var device = AddDevice(hasSources ? Sources() : null, ("Power", Json("$.power", "Meter")));

        // Assert
        AssertStatus(device, ServiceStatus.Error, false, "Power: There is no source named Meter.", "Error");
    }

    [Fact]
    public async Task WhenNoSourceHasAnsweredYet_ThenTheStatusIsStarting()
    {
        // Arrange
        _handler.Hold(MeterUrl);

        // Act
        var device = AddDevice(Sources(("Meter", Meter)), ("Power", Json("$.power", "Meter")));
        await WaitForRequestsAsync(MeterUrl, 1);

        // Assert
        AssertStatus(device, ServiceStatus.Starting, false, null, "Default");
        Assert.Null(device.LastUpdated);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, null)]
    [InlineData(HttpStatusCode.InternalServerError, "Source Modem: The server answered 500.")]
    public async Task WhenOneSourceHasNotBeenTriedYet_ThenTheStatusIsStarting(HttpStatusCode statusCodeOfTheOther, string? message)
    {
        // Arrange
        _handler.Hold(MeterUrl);
        _handler.Answer(ModemUrl, "{}", statusCodeOfTheOther);

        // Act
        var device = AddMeterAndModem();
        await WaitForReadsAsync(1);

        // Assert
        AssertStatus(device, ServiceStatus.Starting, false, message, "Default");
    }

    [Fact]
    public async Task WhenAllSourcesHaveAnswered_ThenTheStatusIsRunning()
    {
        // Act
        var device = AddMeterAndModem();
        await WaitForReadsAsync(2);

        // Assert
        AssertStatus(device, ServiceStatus.Running, true, null, "Default");
        Assert.Equal(_graph.TimeProvider.Start, device.LastUpdated);
        Assert.Equal((1m, 57m), (_graph.Read("/Device/Power"), _graph.Read("/Device/Channels")));
    }

    [Fact]
    public async Task WhenSomeSourcesFail_ThenTheStatusNamesOnlyThemUntilTheyRecover()
    {
        // Arrange
        var device = AddMeterAndModem();
        await WaitForReadsAsync(2);
        _handler.Answer(ModemUrl, "", HttpStatusCode.InternalServerError);
        _handler.Answer(MeterUrl, """{"power":2}""");

        // Act & Assert
        _graph.TimeProvider.Advance(Minute);
        await WaitForReadsAsync(4);
        AssertStatus(device, ServiceStatus.Running, false, "Source Modem: The server answered 500.", "Warning");
        Assert.Equal((2m, null), (_graph.Read("/Device/Power"), _graph.Read("/Device/Channels")));
        Assert.Equal(_graph.TimeProvider.Start + Minute, device.LastUpdated);

        _handler.Answer(ModemUrl, """{"channels":58}""");
        _graph.TimeProvider.Advance(RetryDelay);
        await WaitForReadsAsync(5);
        AssertStatus(device, ServiceStatus.Running, true, null, "Default");
        Assert.Equal(58m, _graph.Read("/Device/Channels"));
        Assert.Equal(_graph.TimeProvider.Start + Minute + RetryDelay, device.LastUpdated);
    }

    [Fact]
    public async Task WhenTheOnlySourceFailsAndRecovers_ThenTheIconIsNeverYellow()
    {
        // Arrange
        var colors = new ConcurrentQueue<string?>();
        using var subscription = _graph.Context.GetPropertyChangeObservable(ImmediateScheduler.Instance).Subscribe(change =>
        {
            if (change.Property.Name == nameof(HttpSubject.IconColor))
            {
                colors.Enqueue(change.GetNewValue<string?>());
            }
        });
        AddDevice(Sources(("Meter", Meter)));
        await WaitForReadsAsync(1);

        // Act
        _handler.Answer(MeterUrl, "", HttpStatusCode.InternalServerError);
        _graph.TimeProvider.Advance(Minute);
        await WaitForReadsAsync(2);
        _handler.Answer(MeterUrl, "{}");
        _graph.TimeProvider.Advance(RetryDelay);
        await WaitForReadsAsync(3);

        // Assert
        Assert.Equal(["Error", "Default"], colors);
    }

    [Fact]
    public async Task WhenAllSourcesFail_ThenTheStatusIsErrorAndNamesEachOfThem()
    {
        // Arrange
        _handler.Answer(MeterUrl, "", HttpStatusCode.InternalServerError);
        _handler.Answer(ModemUrl, "no JSON");

        // Act
        var device = AddMeterAndModem();
        await WaitForReadsAsync(2);

        // Assert
        AssertStatus(device, ServiceStatus.Error, false, "Source Meter: The server answered 500.; Source Modem: The answer is not JSON.", "Error");
        Assert.Null(device.LastUpdated);
    }

    [Fact]
    public async Task WhenAResultDoesNotFit_ThenTheStatusStaysRunningAndNamesTheEntry()
    {
        // Arrange
        _handler.Answer(MeterUrl, """{"power":"high"}""");

        // Act
        var device = AddDevice(Sources(("Meter", Meter)), ("Pv", new VirtualProperty
        {
            Properties = new Dictionary<string, VirtualProperty> { ["Power"] = Json("$.power", "Meter") }
        }));
        await WaitForReadsAsync(1);

        // Assert
        AssertStatus(device, ServiceStatus.Running, true, "Pv/Power: " + NotANumber, "Default");
    }

    [Fact]
    public async Task WhenSeveralThingsAreWrong_ThenTheStatusMessageNamesAllOfThem()
    {
        // Arrange
        _handler.Answer(MeterUrl, """{"power":"high"}""");
        _handler.Answer(ModemUrl, "", HttpStatusCode.NotFound);

        // Act
        var device = AddDevice(
            Sources(("Meter", Meter), ("Modem", Modem), ("Broken", new HttpSource())),
            ("Power", Json("$.power", "Meter")), ("Bad", Json("$.power", "Other")));
        await WaitForReadsAsync(2);

        // Assert
        string[] messages =
        [
            "Source Broken: The URL must be an absolute http or https URL.",
            "Bad: There is no source named Other.",
            "Source Modem: The server answered 404.",
            "Power: " + NotANumber
        ];
        AssertStatus(device, ServiceStatus.Error, false, string.Join("; ", messages), "Error");
    }

    [Fact]
    public async Task WhenTheConfigurationIsEditedWhileItRuns_ThenTheSourcesOfTheAttachStillCount()
    {
        // Arrange
        var answer = _handler.Hold(MeterUrl);
        var device = AddDevice(Sources(("Meter", Meter)), ("Power", Json("$.power", "Meter")));
        await WaitForRequestsAsync(MeterUrl, 1);

        // Act
        device.Sources = null;
        answer.SetResult(new HttpResponseMessage { Content = new StringContent("""{"power":2}""") });
        await WaitForReadsAsync(1);

        // Assert
        AssertStatus(device, ServiceStatus.Running, true, null, "Default");
        Assert.Equal(2m, _graph.Read("/Device/Power"));
    }

    [Fact]
    public async Task WhenAJsonEntryIsInANestedSubject_ThenItAndTheExpressionsOverItFollowTheAnswers()
    {
        // Arrange
        AddDevice(Sources(("Meter", Meter)), ("Pv", new VirtualProperty
        {
            Properties = new Dictionary<string, VirtualProperty>
            {
                ["Power"] = Json("$.power", "Meter"),
                ["Double"] = Expression("Power * 2")
            }
        }));
        await WaitForReadsAsync(1);
        var changes = new ConcurrentQueue<object?>();
        using var subscription = _graph.Context.GetPropertyChangeObservable(ImmediateScheduler.Instance).Subscribe(change =>
        {
            if (change.Property.Name is "Power" or "Double")
            {
                changes.Enqueue(change.GetNewValue<object?>());
            }
        });
        _handler.Answer(MeterUrl, """{"power":21}""");

        // Act
        _graph.TimeProvider.Advance(Minute);
        await WaitForReadsAsync(2);

        // Assert
        Assert.Equal([21m, 42m], changes.Cast<decimal>().Order());
        Assert.Equal((21m, 42m), (_graph.Read("/Device/Pv/Power"), _graph.Read("/Device/Pv/Double")));
    }

    [Fact]
    public async Task WhenAJsonEntryHasAnAggregate_ThenItCombinesTheValuesThatItsQuerySelects()
    {
        // Arrange
        _handler.Answer(ModemUrl, """{"channels":[{"type":"sc_qam","snr":40},{"type":"ofdm","snr":38},{"type":"sc_qam","snr":36}]}""");

        // Act
        var device = AddDevice(
            Sources(("Modem", Modem)),
            ("ChannelCount", Json("$.channels[*]", "Modem") with { Aggregate = VirtualAggregate.Count }),
            ("WorstQamSnr", Json("$.channels[?@.type == 'sc_qam'].snr", "Modem") with { Aggregate = VirtualAggregate.Min }));
        await WaitForReadsAsync(1);

        // Assert
        AssertStatus(device, ServiceStatus.Running, true, null, "Default");
        Assert.Equal((3m, 36m), (_graph.Read("/Device/ChannelCount"), _graph.Read("/Device/WorstQamSnr")));
    }

    [Fact]
    public async Task WhenAQueryWithoutAggregateFindsSeveralValues_ThenTheStatusNamesTheEntry()
    {
        // Arrange
        _handler.Answer(ModemUrl, """{"channels":[{"snr":40},{"snr":38}]}""");

        // Act
        var device = AddDevice(Sources(("Modem", Modem)), ("Snr", Json("$.channels[*].snr", "Modem")));
        await WaitForReadsAsync(1);

        // Assert
        AssertStatus(device, ServiceStatus.Running, true, "Snr: The query finds 2 values; set aggregate to combine them.", "Default");
        Assert.Null(_graph.Read("/Device/Snr"));
    }

    [Fact]
    public void WhenAnEntryIsNamedAfterADeclaredProperty_ThenTheMessageNamesTheSubjectType()
    {
        // Act
        var device = AddDevice(Sources(("Meter", Meter)), (nameof(HttpSubject.LastUpdated), Expression("1")));

        // Assert
        Assert.Equal("LastUpdated: The name LastUpdated is taken by a property of the HTTP subject.", device.StatusMessage);
    }

    [Fact]
    public async Task WhenRemovedAfterAnAnswer_ThenItIsStoppedAndKeepsTheTimeOfTheLastUpdate()
    {
        // Arrange
        var device = AddMeterAndModem();
        await WaitForReadsAsync(2);
        _handler.Answer(ModemUrl, "", HttpStatusCode.InternalServerError);
        _graph.TimeProvider.Advance(Minute);
        await WaitForReadsAsync(4);

        // Act
        _graph.Remove("Device");

        // Assert
        AssertStopped(device);
        Assert.Equal(_graph.TimeProvider.Start + Minute, device.LastUpdated);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task WhenRemovedDuringARequest_ThenItsAnswerLeavesItStopped(HttpStatusCode statusCode)
    {
        // Arrange
        var answer = _handler.Hold(MeterUrl, ignoreCancellation: true);
        var device = AddDevice(Sources(("Meter", Meter)), ("Power", Json("$.power", "Meter")));
        var power = device.TryGetRegisteredProperty("Power")!;
        await WaitForRequestsAsync(MeterUrl, 1);

        // Act
        _graph.Remove("Device");
        answer.SetResult(new HttpResponseMessage(statusCode) { Content = new StringContent("""{"power":2}""") });

        // Assert
        AssertStopped(device);
        await AssertStaysFalseAsync(() => device.Status != ServiceStatus.Stopped || device.StatusMessage is not null || power.GetValue() is not null);
        AssertStopped(device);
        Assert.Null(device.LastUpdated);
    }

    [Theory]
    [InlineData(nameof(HttpSubject.IsConnected))]
    [InlineData(nameof(HttpSubject.Status))]
    public async Task WhenRemovedWhileALoopWritesTheStatus_ThenItEndsStopped(string propertyName)
    {
        // Arrange
        var hook = new PropertyWriteHook(propertyName);
        _graph.Context.AddService(hook);
        _handler.Answer(MeterUrl, "", HttpStatusCode.InternalServerError);
        var device = AddDevice(Sources(("Meter", Meter)));
        await WaitForReadsAsync(1);
        _handler.Answer(MeterUrl, "{}");
        var removal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        // The write that goes on after the removal has the status from before it.
        hook.RunBeforeNextWrite(() => removal.SetResult(RunFromAnotherThread(() => _graph.Remove("Device"))));

        // Act
        _graph.TimeProvider.Advance(RetryDelay);

        // Assert
        Assert.True(await removal.Task.WaitAsync(TestTimeouts.Default));
        // The loop logs the recovery once it has written the status.
        await AsyncTestHelpers.WaitUntilAsync(() => _logger.Entries.Any(entry => entry.Level == LogLevel.Information));
        AssertStopped(device);
    }

    [Theory]
    [InlineData(nameof(HttpSubject.StatusMessage))]
    [InlineData(nameof(HttpSubject.LastUpdated))]
    [InlineData(nameof(HttpSubject.IsConnected))]
    [InlineData(nameof(HttpSubject.Status))]
    public async Task WhenRemovedAndAddedAgainWhileALoopWritesTheStatus_ThenTheStatusOfTheNewAttachStays(string propertyName)
    {
        // Arrange
        var hook = new PropertyWriteHook(propertyName);
        _graph.Context.AddService(hook);
        _handler.Answer(MeterUrl, "", HttpStatusCode.InternalServerError);
        var device = AddDevice(Sources(("Meter", Meter)));
        await WaitForReadsAsync(1);
        _handler.Answer(MeterUrl, "{}");
        var change = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        hook.RunBeforeNextWrite(() =>
        {
            // The new attach has no answer, so its status is another one than that of the loop.
            _handler.Hold(MeterUrl);
            change.SetResult(RunFromAnotherThread(() =>
            {
                _graph.Remove("Device");
                _graph.Add("Device", device);
            }));
        });

        // Act
        _graph.TimeProvider.Advance(RetryDelay);

        // Assert
        Assert.True(await change.Task.WaitAsync(TestTimeouts.Default));
        // The loop of the first attach logs the recovery once it has written the status.
        await AsyncTestHelpers.WaitUntilAsync(() => _logger.Entries.Any(entry => entry.Level == LogLevel.Information));
        AssertStatus(device, ServiceStatus.Starting, false, null, "Default");
        Assert.Null(device.LastUpdated);
    }

    [Fact]
    public async Task WhenRemovedAndAddedAgain_ThenItStartsOverAndReadsAgain()
    {
        // Arrange
        var device = AddDevice(Sources(("Meter", Meter)), ("Power", Json("$.power", "Meter")));
        await WaitForReadsAsync(1);
        var answer = _handler.Hold(MeterUrl);

        // Act & Assert
        _graph.Remove("Device");
        _graph.Add("Device", device);
        await WaitForRequestsAsync(MeterUrl, 2);
        AssertStatus(device, ServiceStatus.Starting, false, null, "Default");
        Assert.Null(device.LastUpdated);
        Assert.Null(_graph.Read("/Device/Power"));

        answer.SetResult(new HttpResponseMessage { Content = new StringContent("""{"power":2}""") });
        await WaitForReadsAsync(2);
        AssertStatus(device, ServiceStatus.Running, true, null, "Default");
        Assert.Equal(_graph.TimeProvider.Start, device.LastUpdated);
        Assert.Equal(2m, _graph.Read("/Device/Power"));
    }

    [Fact]
    public async Task WhenAddedAgainWithoutARegistry_ThenTheStatusReportsItAndNothingIsRead()
    {
        // Arrange
        var device = AddDevice(Sources(("Meter", Meter)), ("Power", Json("$.power", "Meter")));
        await WaitForReadsAsync(1);
        _graph.Remove("Device");
        var root = new TestRoot(InterceptorSubjectContext.Create().WithFullPropertyTracking().WithLifecycle());

        // Act
        root.Children = new Dictionary<string, IInterceptorSubject> { ["Device"] = device };

        // Assert
        AssertStatus(device, ServiceStatus.Error, false, "The HTTP subject needs a context with a registry.", "Error");
        Assert.Equal("No properties were added to a subject without a title: The HTTP subject needs a context with a registry.", Assert.Single(_logger.Errors));
        Assert.Null(device.LastUpdated);
        await AssertStaysFalseAsync(() => _handler.GetRequestCount(MeterUrl) > 1);
    }

    [Fact]
    public async Task WhenAMessageIsLogged_ThenItNamesTheSubjectByItsPathAndNotTheUrl()
    {
        // Arrange
        _handler.Answer(MeterUrl, "", HttpStatusCode.InternalServerError);

        // Act
        AddDevice(Sources(("Meter", Meter)));
        await WaitForReadsAsync(1);

        // Assert
        Assert.Equal("The source Meter of /Device could not be read: The server answered 500.", Assert.Single(_logger.Entries).Message);
    }
}
