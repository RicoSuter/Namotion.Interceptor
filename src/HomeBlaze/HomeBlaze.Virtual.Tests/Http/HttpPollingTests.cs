using System.Collections.Concurrent;
using System.Net;
using HomeBlaze.Virtual.Http;
using HomeBlaze.Virtual.Model;
using HomeBlaze.Virtual.Tests.Testing;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Testing;
using static HomeBlaze.Virtual.Tests.Testing.TestHttpPolling;

namespace HomeBlaze.Virtual.Tests.Http;

public class HttpPollingTests
{
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(30);

    // Bounds only the checks that something does not happen.
    private static readonly TimeSpan ShortTime = TimeSpan.FromMilliseconds(200);

    private static TestHttpPolling CreatePowerAndSpeed(ILogger? logger = null)
    {
        var test = new TestHttpPolling(new Dictionary<string, VirtualProperty>
        {
            ["Power"] = JsonNumber("power"),
            ["Voltage"] = JsonNumber("voltage"),
            ["Speed"] = JsonNumber("speed", "Modem")
        }, logger);
        test.Handler.Answer(MeterUrl, """{"power":1,"voltage":230}""");
        test.Handler.Answer(ModemUrl, """{"speed":100}""");
        return test;
    }

    private static HttpResponseMessage CreateAnswer(string text, Action? onRead = null) => new() { Content = new TestHttpContent(text, onRead) };

    private static Task AssertStaysFalseAsync(Func<bool> condition) =>
        Assert.ThrowsAsync<TimeoutException>(() => AsyncTestHelpers.WaitUntilAsync(condition, ShortTime, TimeSpan.FromMilliseconds(5)));

    [Theory]
    [InlineData(60, true, 60)]
    [InlineData(60, false, 30)]
    [InlineData(5, false, 5)]
    [InlineData(5, true, 5)]
    public void WhenAReadEnds_ThenTheDelayDependsOnItsSuccess(int interval, bool succeeded, int expected)
    {
        // Act
        var delay = HttpPolling.GetDelay(TimeSpan.FromSeconds(interval), succeeded);

        // Assert
        Assert.Equal(TimeSpan.FromSeconds(expected), delay);
    }

    [Fact]
    public async Task WhenStarted_ThenEachSourceIsReadAtOnceAndOncePerInterval()
    {
        // Arrange
        using var test = CreatePowerAndSpeed();

        // Act
        test.Start(new Dictionary<string, HttpSource>
        {
            ["Meter"] = new() { Url = MeterUrl },
            ["Modem"] = new() { Url = ModemUrl, Interval = TimeSpan.FromSeconds(90) }
        });
        await test.WaitForReadsAsync(2);
        var firstStates = test.Polling.States;
        test.Time.Advance(Minute);
        await test.WaitForReadsAsync(3);
        var countsAfterAMinute = (test.Handler.GetRequestCount(MeterUrl), test.Handler.GetRequestCount(ModemUrl));
        test.Time.Advance(RetryDelay);
        await test.WaitForReadsAsync(4);

        // Assert
        Assert.Equal(["Meter", "Modem"], firstStates.Select(state => state.Name));
        Assert.All(firstStates, state => Assert.Equal((true, null, test.Time.Start), (state.HasSucceeded, state.Error, state.LastSuccess)));
        Assert.Equal((2, 1), countsAfterAMinute);
        Assert.Equal((2, 2), (test.Handler.GetRequestCount(MeterUrl), test.Handler.GetRequestCount(ModemUrl)));
        Assert.Equal(test.Time.Start + Minute, test.GetState("Meter").LastSuccess);
        Assert.Equal((1m, 100m), (test.Read("Power"), test.Read("Speed")));
    }

    [Fact]
    public void WhenStarted_ThenTheStatesAreNotTriedYet()
    {
        // Arrange
        using var test = CreatePowerAndSpeed();
        test.Handler.Hold(MeterUrl);

        // Act
        test.Start("Meter");

        // Assert
        Assert.Equal(new HttpSourceState("Meter", null, null, null), Assert.Single(test.Polling.States));
    }

    [Fact]
    public async Task WhenStarted_ThenTheLoopsDoNotRunInTheExecutionContextOfTheCaller()
    {
        // Arrange
        using var test = CreatePowerAndSpeed();
        var callerState = new AsyncLocal<string?> { Value = "a transaction of the caller" };
        var statesOfLoop = new ConcurrentQueue<string?>();
        test.Polling.Changed = () => statesOfLoop.Enqueue(callerState.Value);

        // Act
        test.Start("Meter");
        await test.WaitForReadsAsync(1);

        // Assert
        Assert.Equal([null], statesOfLoop);
    }

    [Fact]
    public async Task WhenAnAnswerArrives_ThenAllItsValuesAreStoredBeforeOneIsPublished()
    {
        // Arrange
        using var test = new TestHttpPolling(new Dictionary<string, VirtualProperty>
        {
            ["Errors"] = JsonNumber("errors"),
            ["Total"] = JsonNumber("total"),
            ["Ratio"] = new() { Expression = "./Errors / ./Total", DataType = VirtualDataType.Number }
        });
        var ratios = new ConcurrentQueue<object?>();
        using var subscription = test.Observe("Ratio", ratios.Enqueue);
        test.Handler.Answer(MeterUrl, """{"errors":1,"total":10}""");

        // Act
        test.Start("Meter");
        await test.WaitForReadsAsync(1);
        test.Handler.Answer(MeterUrl, """{"errors":2,"total":100}""");
        test.Time.Advance(Minute);
        await test.WaitForReadsAsync(2);

        // Assert
        Assert.Equal([0.1m, 0.02m], ratios);
    }

    [Fact]
    public async Task WhenASourceFails_ThenItsValuesAreEmptyAndThoseOfTheOtherSourceStay()
    {
        // Arrange
        using var test = CreatePowerAndSpeed();
        test.Start("Meter", "Modem");
        await test.WaitForReadsAsync(2);
        var powers = new ConcurrentQueue<object?>();
        using var subscription = test.Observe("Power", powers.Enqueue);
        test.Handler.Answer(MeterUrl, "", HttpStatusCode.InternalServerError);

        // Act
        test.Time.Advance(Minute);
        await test.WaitForReadsAsync(4);

        // Assert
        Assert.Equal([null], powers);
        Assert.Equal((null, null, 100m), (test.Read("Power"), test.Read("Voltage"), test.Read("Speed")));
        Assert.Equal(new HttpSourceState("Meter", false, "The server answered 500.", test.Time.Start), test.GetState("Meter"));
        Assert.Equal(new HttpSourceState("Modem", true, null, test.Time.Start + Minute), test.GetState("Modem"));
        Assert.Equal([RetryDelay, Minute], test.Delays.Skip(2).Order());
    }

    [Fact]
    public async Task WhenASourceRecovers_ThenItsValuesAreBackAndOneWarningWasLogged()
    {
        // Arrange
        using var test = CreatePowerAndSpeed();
        test.Handler.Answer(MeterUrl, "", HttpStatusCode.InternalServerError);
        test.Start("Meter");
        await test.WaitForReadsAsync(1);
        test.Time.Advance(RetryDelay);
        await test.WaitForReadsAsync(2);
        test.Handler.Answer(MeterUrl, """{"power":2}""");

        // Act
        test.Time.Advance(RetryDelay);
        await test.WaitForReadsAsync(3);

        // Assert
        Assert.Equal(2m, test.Read("Power"));
        Assert.Equal(new HttpSourceState("Meter", true, null, test.Time.Start + Minute), test.GetState("Meter"));
        Assert.Equal([LogLevel.Warning, LogLevel.Information], test.Logger.Entries.Select(entry => entry.Level));
        Assert.All(test.Logger.Entries, entry => Assert.Contains("Meter", entry.Message));
        Assert.All(test.Logger.Entries, entry => Assert.Contains(Label, entry.Message));
        Assert.Equal($"The source Meter of {Label} could not be read: The server answered 500.", test.Logger.Warnings.Single());
        Assert.All(test.Logger.Entries, entry => Assert.DoesNotContain("meter.local", entry.Message));
    }

    [Fact]
    public async Task WhenStoppedDuringARequest_ThenItsAnswerChangesNothing()
    {
        // Arrange
        using var test = CreatePowerAndSpeed();
        test.Start("Meter");
        await test.WaitForReadsAsync(1);
        var changes = 0;
        test.Polling.Changed = () => Interlocked.Increment(ref changes);
        var answer = test.Handler.Hold(MeterUrl, ignoreCancellation: true);
        test.Time.Advance(Minute);
        await AsyncTestHelpers.WaitUntilAsync(() => test.Handler.GetRequestCount(MeterUrl) == 2);
        var states = test.Polling.States;

        // Act
        test.Polling.Stop();
        answer.SetResult(CreateAnswer("""{"power":2}"""));

        // Assert
        await AssertStaysFalseAsync(() => !Equals(test.Read("Power"), 1m) || test.Polling.States != states || Volatile.Read(ref changes) > 0);
        Assert.Empty(test.Logger.Entries);
    }

    [Fact]
    public async Task WhenStoppedAfterTheAnswerWasRead_ThenItChangesNothing()
    {
        // Arrange
        using var test = CreatePowerAndSpeed();
        var isStopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        test.Handler.Answer(MeterUrl, () => CreateAnswer("""{"power":2}""", () =>
        {
            // On the thread of the loop, which then goes on with the complete answer.
            test.Polling.Stop();
            isStopped.SetResult();
        }));

        // Act
        test.Start("Meter");
        await isStopped.Task.WaitAsync(TestTimeouts.Default);

        // Assert
        await AssertStaysFalseAsync(() => test.Read("Power") is not null || test.GetState("Meter").HasSucceeded is not null);
        Assert.Empty(test.Delays);
    }

    [Fact]
    public async Task WhenStartedAgainAfterTheAnswerWasRead_ThenOnlyTheNewAnswerCounts()
    {
        // Arrange
        using var test = CreatePowerAndSpeed();
        var newAnswer = test.Handler.Hold(MeterUrl);
        var isRestarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        test.Handler.Answer(MeterUrl, () => CreateAnswer("""{"power":2}""", () =>
        {
            newAnswer = test.Handler.Hold(MeterUrl);
            test.Polling.Stop();
            test.Start("Meter");
            isRestarted.SetResult();
        }));

        // Act
        test.Start("Meter");
        await isRestarted.Task.WaitAsync(TestTimeouts.Default);

        // Assert
        await AssertStaysFalseAsync(() => test.Read("Power") is not null || test.GetState("Meter").HasSucceeded is not null);
        newAnswer.SetResult(CreateAnswer("""{"power":3}"""));
        await test.WaitForReadsAsync(1);
        Assert.Equal(3m, test.Read("Power"));
        Assert.Single(test.Delays);
    }

    [Fact]
    public async Task WhenStoppedWhileAValueIsPublished_ThenTheLoopEnds()
    {
        // Arrange
        using var test = CreatePowerAndSpeed();
        var voltages = new ConcurrentQueue<object?>();
        using var voltageSubscription = test.Observe("Voltage", voltages.Enqueue);
        var stops = new ConcurrentQueue<bool>();
        // From another thread and waited for, which would not end if values were published under the lock of the polling.
        using var powerSubscription = test.Observe("Power", _ =>
            stops.Enqueue(DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(test.Polling.Stop).Wait(TestTimeouts.Default)));
        var isNotified = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        test.Polling.Changed = () => isNotified.TrySetResult();

        // Act
        test.Start("Meter");
        await isNotified.Task.WaitAsync(TestTimeouts.Default);
        test.Time.Advance(Minute);

        // Assert
        await AssertStaysFalseAsync(() => test.Handler.GetRequestCount(MeterUrl) > 1);
        Assert.Equal([true], stops);
        Assert.Equal([230m], voltages);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhenStartedAgain_ThenOnlyOneLoopPerSourceRuns(bool isStoppedBefore)
    {
        // Arrange
        using var test = CreatePowerAndSpeed();
        test.Start("Meter", "Modem");
        await test.WaitForReadsAsync(2);

        // Act
        if (isStoppedBefore)
        {
            test.Polling.Stop();
        }

        test.Start("Meter", "Modem");
        await test.WaitForReadsAsync(4);
        test.Time.Advance(Minute);
        await test.WaitForReadsAsync(6);
        test.Time.Advance(Minute);
        await test.WaitForReadsAsync(8);

        // Assert
        Assert.Equal((4, 4), (test.Handler.GetRequestCount(MeterUrl), test.Handler.GetRequestCount(ModemUrl)));
        Assert.Equal(8, test.Delays.Count);
    }

    [Fact]
    public async Task WhenStartedAgain_ThenTheValuesOfTheEarlierRunAreClearedAndPublished()
    {
        // Arrange
        using var test = CreatePowerAndSpeed();
        test.Start("Meter");
        await test.WaitForReadsAsync(1);
        test.Polling.Stop();
        var valueAfterStop = test.Read("Power");
        var powers = new ConcurrentQueue<object?>();
        using var subscription = test.Observe("Power", powers.Enqueue);
        test.Handler.Hold(MeterUrl);

        // Act
        test.Start("Meter");

        // Assert
        Assert.Equal(1m, valueAfterStop);
        Assert.Equal([null], powers);
        Assert.Null(test.Read("Power"));
        Assert.Equal(new HttpSourceState("Meter", null, null, null), Assert.Single(test.Polling.States));
    }

    [Fact]
    public async Task WhenAnObserverThrows_ThenTheOtherValuesArePublishedAndTheLoopGoesOn()
    {
        // Arrange
        using var test = CreatePowerAndSpeed();
        var voltages = new ConcurrentQueue<object?>();
        using var powerSubscription = test.Observe("Power", _ => throw new InvalidOperationException("The observer failed."));
        using var voltageSubscription = test.Observe("Voltage", voltages.Enqueue);
        test.Polling.Changed = () => throw new InvalidOperationException("The status failed.");

        // Act
        test.Start("Meter");
        await test.WaitForReadsAsync(1);
        test.Handler.Answer(MeterUrl, """{"power":2,"voltage":231}""");
        test.Time.Advance(Minute);
        await test.WaitForReadsAsync(2);

        // Assert
        Assert.Equal([230m, 231m], voltages);
        Assert.Equal(
            ["The observer failed.", "The status failed.", "The observer failed.", "The status failed."],
            test.Logger.Entries.Where(entry => entry.Level == LogLevel.Error).Select(entry => entry.Exception!.Message));
        Assert.All(test.Logger.Entries, entry => Assert.Contains(Label, entry.Message));
        Assert.True(test.GetState("Meter").HasSucceeded);
    }

    [Fact]
    public async Task WhenAssigningTheChildrenOfAListThrows_ThenItIsLoggedAndTheLoopGoesOn()
    {
        // Arrange
        using var test = new TestHttpPolling(new Dictionary<string, VirtualProperty>
        {
            ["Channels"] = new()
            {
                Json = "channels",
                Source = "Modem",
                Key = "id",
                Items = new Dictionary<string, VirtualProperty> { ["Snr"] = JsonNumber("snr") with { Source = null } }
            }
        });
        test.Handler.Answer(ModemUrl, """{"channels":[{"id":1,"snr":40}]}""");
        using var subscription = test.Observe("Channels", _ => throw new InvalidOperationException("The observer failed."));

        // Act
        test.Start("Modem");
        await test.WaitForReadsAsync(1);
        test.Handler.Answer(ModemUrl, """{"channels":[{"id":1,"snr":40},{"id":7,"snr":30}]}""");
        test.Time.Advance(Minute);
        await test.WaitForReadsAsync(2);
        // The keys of the third answer are those the property holds, so it takes the children over without assigning;
        // their values follow from the answer after it.
        test.Handler.Answer(ModemUrl, """{"channels":[{"id":1,"snr":41},{"id":7,"snr":31}]}""");
        test.Time.Advance(Minute);
        await test.WaitForReadsAsync(3);
        test.Handler.Answer(ModemUrl, """{"channels":[{"id":1,"snr":42},{"id":7,"snr":32}]}""");
        test.Time.Advance(Minute);
        await test.WaitForReadsAsync(4);

        // Assert
        Assert.Equal(
            [("The list Channels of /Devices/Test could not be updated.", "The observer failed."), ("The list Channels of /Devices/Test could not be updated.", "The observer failed.")],
            test.Logger.Entries.Where(entry => entry.Level == LogLevel.Error).Select(entry => (entry.Message, entry.Exception!.Message)));
        Assert.True(test.GetState("Modem").HasSucceeded);
        Assert.Equal((42m, 32m), (test.TryReadPath("Channels[1]/Snr"), test.TryReadPath("Channels[7]/Snr")));
    }

    [Fact]
    public async Task WhenTheLoggerThrows_ThenTheValuesArePublishedAndTheLoopGoesOn()
    {
        // Arrange
        using var test = CreatePowerAndSpeed(new ThrowingLogger());
        var powers = new ConcurrentQueue<object?>();
        using var subscription = test.Observe("Power", powers.Enqueue);
        var changes = 0;
        test.Polling.Changed = () => Interlocked.Increment(ref changes);
        test.Start("Meter");
        await test.WaitForReadsAsync(1);
        test.Handler.Answer(MeterUrl, "", HttpStatusCode.InternalServerError);

        // Act
        test.Time.Advance(Minute);
        await test.WaitForReadsAsync(2);
        test.Handler.Answer(MeterUrl, """{"power":2}""");
        test.Time.Advance(RetryDelay);
        await test.WaitForReadsAsync(3);

        // Assert
        Assert.Equal([1m, null, 2m], powers);
        Assert.Equal(3, Volatile.Read(ref changes));
    }

    [Fact]
    public async Task WhenAResultDoesNotFit_ThenTheEntryHasAnErrorAndTheSourceCountsAsRead()
    {
        // Arrange
        using var test = CreatePowerAndSpeed();
        var errors = new ConcurrentQueue<string?>();
        test.Polling.Changed = () => errors.Enqueue(test.GetEntry("Power").Error);
        test.Handler.Answer(MeterUrl, """{"power":"high","voltage":230}""");

        // Act
        test.Start("Meter");
        await test.WaitForReadsAsync(1);

        // Assert
        Assert.NotNull(Assert.Single(errors));
        Assert.Equal((null, 230m), (test.Read("Power"), test.Read("Voltage")));
        Assert.True(test.GetState("Meter").HasSucceeded);
        Assert.Equal([Minute], test.Delays);
    }

    [Fact]
    public async Task WhenAReadFailsUnexpectedly_ThenItCountsAsFailedAndTheLoopGoesOn()
    {
        // Arrange
        using var test = CreatePowerAndSpeed();
        test.Handler.Answer(MeterUrl, () => throw new InvalidOperationException(MeterUrl));

        // Act
        test.Start("Meter");
        await test.WaitForReadsAsync(1);
        var failedState = test.GetState("Meter");
        test.Handler.Answer(MeterUrl, """{"power":1}""");
        test.Time.Advance(RetryDelay);
        await test.WaitForReadsAsync(2);

        // Assert
        Assert.Equal((false, "The read failed unexpectedly (InvalidOperationException)."), (failedState.HasSucceeded, failedState.Error));
        var warning = Assert.Single(test.Logger.Warnings);
        Assert.DoesNotContain("meter.local", warning);
        Assert.Contains($"   at {typeof(HttpPollingTests).FullName}", warning);
        Assert.All(test.Logger.Entries, entry => Assert.Null(entry.Exception));
        Assert.Equal(1m, test.Read("Power"));
    }

    [Fact]
    public async Task WhenEvaluatingAnAnswerFailsUnexpectedly_ThenTheReadCountsAsFailedAndTheLoopGoesOn()
    {
        // Arrange: an unknown data type makes the converter throw for a value, but not for a missing field.
        using var test = CreatePowerAndSpeed();
        var entry = test.CreateEntry("Power", "power", (VirtualDataType)99);

        // Act
        test.Start(new Dictionary<string, HttpSource> { ["Meter"] = new() { Url = MeterUrl } }, [entry], []);
        await test.WaitForReadsAsync(1);
        var failedState = test.GetState("Meter");
        test.Handler.Answer(MeterUrl, """{"voltage":230}""");
        test.Time.Advance(RetryDelay);
        await test.WaitForReadsAsync(2);

        // Assert
        Assert.Equal((false, "The read failed unexpectedly (ArgumentOutOfRangeException)."), (failedState.HasSucceeded, failedState.Error));
        Assert.True(test.GetState("Meter").HasSucceeded);
        var warning = Assert.Single(test.Logger.Warnings);
        Assert.Contains("   at ", warning);
        Assert.DoesNotContain("Actual value was 99", warning);
        Assert.All(test.Logger.Entries, entry => Assert.Null(entry.Exception));
    }

    [Fact]
    public async Task WhenASourceIsNotValid_ThenItIsNotReadAndHasNoState()
    {
        // Arrange
        using var test = CreatePowerAndSpeed();

        // Act
        test.Start(new Dictionary<string, HttpSource>
        {
            ["Meter"] = new() { Url = MeterUrl, Interval = TimeSpan.Zero },
            ["Modem"] = new() { Url = ModemUrl }
        });
        await test.WaitForReadsAsync(1);

        // Assert
        Assert.Equal(["Modem"], test.Polling.States.Select(state => state.Name));
        Assert.Equal(100m, test.Read("Speed"));
        Assert.Equal(0, test.Handler.GetRequestCount(MeterUrl));
    }

    [Fact]
    public async Task WhenASourceHasNoEntries_ThenItIsReadToo()
    {
        // Arrange
        using var test = new TestHttpPolling(new Dictionary<string, VirtualProperty>());
        var changes = 0;
        test.Polling.Changed = () => Interlocked.Increment(ref changes);
        test.Handler.Answer(ModemUrl, "{}");

        // Act
        test.Start("Modem");
        await test.WaitForReadsAsync(1);

        // Assert
        Assert.True(test.GetState("Modem").HasSucceeded);
        Assert.Equal(1, Volatile.Read(ref changes));
    }

    [Fact]
    public void WhenStoppedWithoutAStart_ThenNothingHappens()
    {
        // Arrange
        using var test = CreatePowerAndSpeed();

        // Act
        test.Polling.Stop();

        // Assert
        Assert.Empty(test.Polling.States);
    }

    private sealed class ThrowingLogger : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            throw new InvalidOperationException("The logger failed.");
    }
}
