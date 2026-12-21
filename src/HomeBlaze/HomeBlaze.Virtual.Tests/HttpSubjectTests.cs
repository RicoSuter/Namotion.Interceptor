using System.Collections.Concurrent;
using System.Net;
using System.Reactive.Concurrency;
using HomeBlaze.Abstractions;
using HomeBlaze.Storage.Abstractions;
using HomeBlaze.Virtual.Model;
using HomeBlaze.Virtual.Runtime;
using HomeBlaze.Virtual.Tests.Testing;
using HomeBlaze.Virtual.Validation;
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
    private const string ChannelsPath = "/Device/Downstream/Channels";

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

    private static VirtualProperty Integral(string text) => new() { Integral = text, DataType = VirtualDataType.Number, State = new VirtualState() };

    private static Dictionary<string, HttpSource> Sources(params (string Name, HttpSource Source)[] sources) =>
        sources.ToDictionary(source => source.Name, source => source.Source);

    private HttpSubject AddDevice(IReadOnlyDictionary<string, HttpSource>? sources, params (string Name, VirtualProperty Property)[] entries)
    {
        var device = _graph.CreateHttpSubject(_handler, sources, entries.ToDictionary(entry => entry.Name, entry => entry.Property), _logger);
        _graph.Add("Device", device);
        return device;
    }

    private HttpSubject AddMeterAndModem() =>
        AddDevice(Sources(("Meter", Meter), ("Modem", Modem)), ("Power", Json("power", "Meter")), ("Channels", Json("channels", "Modem")));

    // Waits until that many reads were kept, published and shown in the status, and the timers for the next ones exist. The
    // timeout of a request and the integrals wait for a shorter time than any source of these tests.
    private Task WaitForReadsAsync(int count) => AsyncTestHelpers.WaitUntilAsync(
        () => CountReads() >= count, () => $"Expected {count} reads but there were {CountReads()}.", pollInterval: TimeSpan.FromMilliseconds(5));

    private int CountReads() => _graph.TimeProvider.DueTimes.Count(dueTime => dueTime > TimeSpan.FromSeconds(10));

    private Task WaitForRequestsAsync(string url, int count) =>
        AsyncTestHelpers.WaitUntilAsync(() => _handler.GetRequestCount(url) == count, pollInterval: TimeSpan.FromMilliseconds(5));

    // In steps, as an integral does not count a pause of more than 30 seconds.
    private void WaitInSteps(int seconds)
    {
        for (var second = 0; second < seconds; second++)
        {
            _graph.TimeProvider.Advance(TimeSpan.FromSeconds(1));
        }
    }

    // Returns whether the action ended in time.
    private static bool RunFromAnotherThread(Action action) =>
        DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(action).Wait(TestTimeouts.Default);

    private static void AssertStatus(HttpSubject device, ServiceStatus status, bool isConnected, string? message, string iconColor) =>
        Assert.Equal((status, isConnected, message, iconColor), (device.Status, device.IsConnected, device.StatusMessage, device.IconColor));

    private static void AssertStopped(HttpSubject device) => AssertStatus(device, ServiceStatus.Stopped, false, null, "Default");

    private static Task AssertStaysFalseAsync(Func<bool> condition) => Assert.ThrowsAsync<TimeoutException>(
        () => AsyncTestHelpers.WaitUntilAsync(condition, TimeSpan.FromMilliseconds(200), TimeSpan.FromMilliseconds(5)));

    // The spec's example, trimmed to the entries the tests read.
    private static VirtualProperty Downstream() => new()
    {
        Properties = new Dictionary<string, VirtualProperty>
        {
            ["Channels"] = new()
            {
                Json = "downstream.channels",
                Source = "Modem",
                Key = "channelId",
                Items = new Dictionary<string, VirtualProperty>
                {
                    ["FrequencyHz"] = new() { Json = "frequency", DataType = VirtualDataType.Number },
                    ["Frequency"] = Expression("./FrequencyHz / 1000000"),
                    ["Snr"] = new() { Json = "snr", DataType = VirtualDataType.Number }
                }
            }
        }
    };

    private static string ModemAnswer(params (int ChannelId, int Snr)[] channels)
    {
        var items = channels.Select(channel => $$"""{"channelId":{{channel.ChannelId}},"snr":{{channel.Snr}},"frequency":122000000}""");
        return """{"downstream":{"channels":[""" + string.Join(",", items) + "]}}";
    }

    private HttpSubject AddModem()
    {
        _handler.Answer(ModemUrl, """{"downstream":{"channels":[{"channelId":1,"snr":40,"frequency":122000000},{"channelId":15,"snr":38,"frequency":130000000}]}}""");
        return AddDevice(Sources(("Modem", Modem)), ("Downstream", Downstream()));
    }

    private IReadOnlyDictionary<string, VirtualNode> ReadChannels(string path = ChannelsPath) =>
        (IReadOnlyDictionary<string, VirtualNode>)_graph.Read(path)!;

    private string ReadChannelKeys() => string.Join(",", ReadChannels().Keys.Order(StringComparer.Ordinal));

    [Fact]
    public async Task WhenAnEntryIsNotValid_ThenTheStatusIsErrorAndTheOtherEntriesAreRead()
    {
        // Act
        var device = AddDevice(Sources(("Meter", Meter)), ("Bad", new VirtualProperty()), ("Power", Json("power", "Meter")));
        await WaitForReadsAsync(1);

        // Assert
        AssertStatus(device, ServiceStatus.Error, true, "Bad: An entry has exactly one of expression, path, integral, json or properties.", "Error");
        Assert.Equal(1m, _graph.Read("/Device/Power"));
    }

    [Fact]
    public async Task WhenASourceIsNotValid_ThenTheStatusNamesItOnceAndTheOtherSourceIsRead()
    {
        // Act
        var device = AddDevice(
            Sources(("Meter", Meter), ("Broken", new HttpSource { Url = "ftp://secret.local" })),
            ("Power", Json("power", "Meter")), ("Other", Json("power", "Broken")));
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
        var device = AddDevice(Sources(("Meter", Meter with { Interval = TimeSpan.Zero })), ("Power", Json("power", "Meter")));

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
        var device = AddDevice(hasSources ? Sources() : null, ("Power", Json("power", "Meter")));

        // Assert
        AssertStatus(device, ServiceStatus.Error, false, "Power: There is no source named Meter.", "Error");
    }

    [Fact]
    public async Task WhenNoSourceHasAnsweredYet_ThenTheStatusIsStarting()
    {
        // Arrange
        _handler.Hold(MeterUrl);

        // Act
        var device = AddDevice(Sources(("Meter", Meter)), ("Power", Json("power", "Meter")));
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
            Properties = new Dictionary<string, VirtualProperty> { ["Power"] = Json("power", "Meter") }
        }));
        await WaitForReadsAsync(1);

        // Assert
        AssertStatus(device, ServiceStatus.Running, true, "Pv/Power: " + NotANumber, "Default");
    }

    [Fact]
    public async Task WhenSeveralThingsAreWrong_ThenTheStatusMessageNamesAllOfThem()
    {
        // Arrange
        _graph.Add("Storage", new TestStorage { Status = StorageStatus.Initializing });
        _handler.Answer(MeterUrl, """{"power":"high"}""");
        _handler.Answer(ModemUrl, "", HttpStatusCode.NotFound);

        // Act
        var device = AddDevice(
            Sources(("Meter", Meter), ("Modem", Modem), ("Broken", new HttpSource())),
            ("Power", Json("power", "Meter")), ("Bad", Json("power", "Other")), ("Energy", Integral("/Device/Power")));
        await WaitForReadsAsync(2);
        _graph.TimeProvider.Advance(TimeSpan.FromSeconds(1));

        // Assert
        string[] messages =
        [
            "Source Broken: The URL must be an absolute http or https URL.",
            "Bad: There is no source named Other.",
            "Source Modem: The server answered 404.",
            "Power: " + NotANumber,
            "Energy: waits for a storage that has not loaded"
        ];
        AssertStatus(device, ServiceStatus.Error, false, string.Join("; ", messages), "Error");
    }

    [Fact]
    public async Task WhenTheConfigurationIsEditedWhileItRuns_ThenTheSourcesOfTheAttachStillCount()
    {
        // Arrange
        var answer = _handler.Hold(MeterUrl);
        var device = AddDevice(Sources(("Meter", Meter)), ("Power", Json("power", "Meter")));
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
                ["Power"] = Json("power", "Meter"),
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
    public async Task WhenTheSourceOfAnIntegralFails_ThenTheIntegralPausesUntilItRecovers()
    {
        // Arrange
        _graph.Add("History", TestHistoryStore.CreateRecording());
        _handler.Answer(MeterUrl, """{"power":3600}""");
        AddDevice(
            Sources(("Meter", Meter with { Interval = TimeSpan.FromSeconds(20) })),
            ("Power", Json("power", "Meter")), ("Energy", Integral("Power")));
        await WaitForReadsAsync(1);

        // Act: 20 s at 3600, 20 s without a value, 21 s at 3600. The sum is published every 10 s, beginning at 1 s.
        _handler.Answer(MeterUrl, "", HttpStatusCode.InternalServerError);
        WaitInSteps(20);
        await WaitForReadsAsync(2);
        WaitInSteps(19);
        var sumWhileFailing = _graph.Read("/Device/Energy");
        _handler.Answer(MeterUrl, """{"power":3600}""");
        WaitInSteps(1);
        await WaitForReadsAsync(3);
        WaitInSteps(20);
        await WaitForReadsAsync(4);
        WaitInSteps(1);

        // Assert
        Assert.Equal(20d, (double)Assert.IsType<decimal>(sumWhileFailing), 0.0001);
        Assert.Equal(41d, (double)Assert.IsType<decimal>(_graph.Read("/Device/Energy")), 0.0001);
    }

    [Fact]
    public void WhenAVirtualSubjectAndAnHttpSubjectReadEachOther_ThenTheValidatorFindsTheCycleFromBothSides()
    {
        // Arrange
        var device = AddDevice(Sources(("Meter", Meter)), ("Power", Json("power", "Meter")), ("A", Expression("/Virtual/B + Power")));
        var virtualSubject = _graph.CreateVirtualSubject(new Dictionary<string, VirtualProperty> { ["B"] = Expression("/Device/A + 1") });
        _graph.Add("Virtual", virtualSubject);

        // Act
        var deviceIssues = VirtualPropertyValidator.Validate(
            device.GetEntries(), "/Device", VirtualPropertyValidator.GetOtherSubjects(device, _graph.Resolver));
        var virtualSubjectIssues = VirtualPropertyValidator.Validate(
            virtualSubject.GetEntries(), "/Virtual", VirtualPropertyValidator.GetOtherSubjects(virtualSubject, _graph.Resolver));

        // Assert
        Assert.Equal(new VirtualPropertyIssue("A", "The entry reads itself through /Virtual/B."), Assert.Single(deviceIssues));
        Assert.Equal(new VirtualPropertyIssue("B", "The entry reads itself through /Device/A."), Assert.Single(virtualSubjectIssues));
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
        var device = AddDevice(Sources(("Meter", Meter)), ("Power", Json("power", "Meter")));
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
    public void WhenRemovedWhileTheTimerOfTheIntegralsWritesTheStatus_ThenItEndsStopped()
    {
        // Arrange
        var hook = new PropertyWriteHook(nameof(HttpSubject.StatusMessage));
        _graph.Context.AddService(hook);
        _graph.Add("Storage", new TestStorage { Status = StorageStatus.Initializing });
        _handler.Hold(MeterUrl);
        var device = AddDevice(Sources(("Meter", Meter)), ("Energy", Integral("1")));
        var wasRemoved = false;
        hook.RunBeforeNextWrite(() => wasRemoved = RunFromAnotherThread(() => _graph.Remove("Device")));

        // Act: the timer runs on this thread.
        _graph.TimeProvider.Advance(TimeSpan.FromSeconds(1));

        // Assert
        Assert.True(wasRemoved);
        AssertStopped(device);
    }

    [Fact]
    public async Task WhenAHistoryStoreAnswersAfterTheRemoval_ThenItStaysStopped()
    {
        // Arrange
        var store = TestHistoryStore.CreateRecording();
        store.Delay = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _graph.Add("History", store);
        _handler.Hold(MeterUrl);
        var device = AddDevice(Sources(("Meter", Meter)), ("Energy", Integral("1")));
        _graph.TimeProvider.Advance(TimeSpan.FromSeconds(1));

        // Act
        _graph.Remove("Device");
        store.Delay.SetException(new InvalidOperationException("Broken."));

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => _logger.Entries.Any(entry => entry.Exception?.Message == "Broken."));
        await AssertStaysFalseAsync(() => device.StatusMessage is not null || device.Status != ServiceStatus.Stopped);
        AssertStopped(device);
    }

    [Fact]
    public async Task WhenRemovedAndAddedAgain_ThenItStartsOverAndReadsAgain()
    {
        // Arrange
        var device = AddDevice(Sources(("Meter", Meter)), ("Power", Json("power", "Meter")));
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
        var device = AddDevice(Sources(("Meter", Meter)), ("Power", Json("power", "Meter")));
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

    [Fact]
    public async Task WhenAListIsRead_ThenEachChannelIsAChildWithItsValues()
    {
        // Act
        var device = AddModem();
        await WaitForReadsAsync(1);

        // Assert
        AssertStatus(device, ServiceStatus.Running, true, null, "Default");
        Assert.Equal("1,15", ReadChannelKeys());
        Assert.Equal((40m, 122m), (_graph.Read(ChannelsPath + "[1]/Snr"), _graph.Read(ChannelsPath + "[1]/Frequency")));
        Assert.Equal((38m, 130m), (_graph.Read(ChannelsPath + "[15]/Snr"), _graph.Read(ChannelsPath + "[15]/Frequency")));
    }

    [Fact]
    public async Task WhenTheNextAnswerAddsAChannel_ThenItAppearsAndTheOthersKeepTheirIdentity()
    {
        // Arrange
        AddModem();
        await WaitForReadsAsync(1);
        var children = ReadChannels();
        _handler.Answer(ModemUrl, ModemAnswer((1, 41), (7, 30), (15, 38)));

        // Act
        _graph.TimeProvider.Advance(Minute);
        await WaitForReadsAsync(2);

        // Assert
        Assert.Equal("1,15,7", ReadChannelKeys());
        Assert.Same(children["1"], ReadChannels()["1"]);
        Assert.Same(children["15"], ReadChannels()["15"]);
        Assert.Equal((41m, 30m, 38m), (_graph.Read(ChannelsPath + "[1]/Snr"), _graph.Read(ChannelsPath + "[7]/Snr"), _graph.Read(ChannelsPath + "[15]/Snr")));
    }

    [Fact]
    public async Task WhenTheSourceFailsAfterAnAnswer_ThenTheChildrenStayWithoutValues()
    {
        // Arrange
        var device = AddModem();
        await WaitForReadsAsync(1);
        var children = ReadChannels();
        _handler.Answer(ModemUrl, "", HttpStatusCode.InternalServerError);

        // Act
        _graph.TimeProvider.Advance(Minute);
        await WaitForReadsAsync(2);

        // Assert
        AssertStatus(device, ServiceStatus.Error, false, "Source Modem: The server answered 500.", "Error");
        Assert.Same(children, ReadChannels());
        Assert.Equal((null, null), (_graph.Read(ChannelsPath + "[1]/Snr"), _graph.Read(ChannelsPath + "[15]/Snr")));
        Assert.Null(_graph.Read(ChannelsPath + "[1]/FrequencyHz"));
    }

    [Theory]
    [InlineData("""{"downstream":{"channels":null}}""")]
    [InlineData("""{"downstream":{}}""")]
    public async Task WhenTheQueryStopsReturningAList_ThenTheChildrenStayAndTheStatusSaysWhy(string answer)
    {
        // Arrange
        var device = AddModem();
        await WaitForReadsAsync(1);
        var children = ReadChannels();
        _handler.Answer(ModemUrl, answer);

        // Act
        _graph.TimeProvider.Advance(Minute);
        await WaitForReadsAsync(2);

        // Assert
        AssertStatus(device, ServiceStatus.Running, true, "Downstream/Channels: The query finds no list.", "Default");
        Assert.Same(children, ReadChannels());
        Assert.Equal((null, null), (_graph.Read(ChannelsPath + "[1]/Snr"), _graph.Read(ChannelsPath + "[15]/Snr")));
    }

    [Fact]
    public async Task WhenItemsAreSkippedOrFail_ThenTheStatusSaysSo()
    {
        // Arrange
        _handler.Answer(ModemUrl, """{"downstream":{"channels":[{"snr":1},{"channelId":1,"snr":"high"},{"channelId":15,"snr":"low"}]}}""");

        // Act
        var device = AddDevice(Sources(("Modem", Modem)), ("Downstream", Downstream()));
        await WaitForReadsAsync(1);

        // Assert
        const string message = "Downstream/Channels: 1 item without a usable key; Downstream/Channels[*]/Snr: " + NotANumber + " (2 items)";
        AssertStatus(device, ServiceStatus.Running, true, message, "Default");
        Assert.Equal("1,15", ReadChannelKeys());
        Assert.Null(_graph.Read(ChannelsPath + "[1]/Snr"));
    }

    [Fact]
    public async Task WhenTheSubjectAttachesAgain_ThenTheChildrenStayAndFollowTheNextAnswer()
    {
        // Arrange
        var device = AddModem();
        await WaitForReadsAsync(1);
        var children = ReadChannels();

        // Act: a move does not detach, so nothing starts over.
        _graph.Rename("Device", "Moved");

        // Assert
        Assert.Same(children, ReadChannels("/Moved/Downstream/Channels"));
        Assert.Equal(40m, _graph.Read("/Moved/Downstream/Channels[1]/Snr"));

        // Act: a new attach empties the values of the children until the first answer.
        var answer = _handler.Hold(ModemUrl);
        _graph.Remove("Moved");
        _graph.Add("Device", device);
        await WaitForRequestsAsync(ModemUrl, 2);

        // Assert
        Assert.Same(children, ReadChannels());
        Assert.Equal((null, null), (_graph.Read(ChannelsPath + "[1]/Snr"), _graph.Read(ChannelsPath + "[15]/Snr")));

        // Act
        answer.SetResult(new HttpResponseMessage { Content = new StringContent(ModemAnswer((1, 41), (7, 30))) });
        await WaitForReadsAsync(2);

        // Assert
        Assert.Equal("1,7", ReadChannelKeys());
        Assert.Same(children["1"], ReadChannels()["1"]);
        Assert.Equal((41m, 30m), (_graph.Read(ChannelsPath + "[1]/Snr"), _graph.Read(ChannelsPath + "[7]/Snr")));
    }

    [Fact]
    public async Task WhenAnOldRunReconcilesDuringANewRun_ThenTheListEndsAsTheNewRunsAnswer()
    {
        // Arrange
        var hook = new PropertyWriteHook("Channels");
        _graph.Context.AddService(hook);
        var device = AddModem();
        await WaitForReadsAsync(1);
        var assignments = new ConcurrentQueue<string>();
        using var subscription = _graph.Context.GetPropertyChangeObservable(ImmediateScheduler.Instance).Subscribe(change =>
        {
            if (change.Property.Name == "Channels")
            {
                assignments.Enqueue(string.Join(",", change.GetNewValue<IReadOnlyDictionary<string, VirtualNode>>().Keys.Order(StringComparer.Ordinal)));
            }
        });

        // The old run's next answer adds a channel; its assignment waits in the hook, outside the polling and lifecycle locks.
        var isAssigning = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // Set by the hook's thread when it goes on, which can be after the advancing thread returns.
        var wasReleased = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        hook.RunBeforeNextWrite(() =>
        {
            isAssigning.SetResult();
            wasReleased.SetResult(release.Task.Wait(TestTimeouts.Default));
        });
        _handler.Answer(ModemUrl, ModemAnswer((1, 41), (7, 30), (15, 38)));
        // The timer may run the old run's loop on the advancing thread, which then waits in the hook.
        var oldRead = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() => _graph.TimeProvider.Advance(Minute));
        try
        {
            await isAssigning.Task.WaitAsync(TestTimeouts.Default);

            // Act: the device attaches again, which starts a new run under the lifecycle lock, and the new run keeps its
            // answer.
            _handler.Answer(ModemUrl, ModemAnswer((1, 50), (20, 25)));
            await DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() =>
            {
                _graph.Remove("Device");
                _graph.Add("Device", device);
            }).WaitAsync(TestTimeouts.Default);
            await AsyncTestHelpers.WaitUntilAsync(() => Equals(50m, _graph.TryRead(ChannelsPath + "[1]/Snr")));
        }
        finally
        {
            // Also when a wait failed, so that the hook's thread is not left waiting.
            release.TrySetResult();
        }

        await oldRead.WaitAsync(TestTimeouts.Default);

        // Assert: the old run assigns its keys late, then the new run assigns its own.
        Assert.True(await wasReleased.Task.WaitAsync(TestTimeouts.Default));
        await AsyncTestHelpers.WaitUntilAsync(() => assignments.Count == 2);
        Assert.Equal(["1,15,7", "1,20"], assignments);
        Assert.Equal("1,20", ReadChannelKeys());
        Assert.Equal((50m, 25m), (_graph.Read(ChannelsPath + "[1]/Snr"), _graph.Read(ChannelsPath + "[20]/Snr")));

        // Assert: the new run goes on. The old run ended without a timer, so this is the timer of the new run's first read.
        await WaitForReadsAsync(2);
        _handler.Answer(ModemUrl, ModemAnswer((1, 51), (20, 26)));
        _graph.TimeProvider.Advance(Minute);
        await AsyncTestHelpers.WaitUntilAsync(() => Equals(51m, _graph.Read(ChannelsPath + "[1]/Snr")));
        Assert.Equal((26m, "1,20"), (_graph.Read(ChannelsPath + "[20]/Snr"), ReadChannelKeys()));
        Assert.Equal(["1,15,7", "1,20"], assignments);
    }
}
