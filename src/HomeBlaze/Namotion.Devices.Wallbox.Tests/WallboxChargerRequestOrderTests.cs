using System.Collections.Concurrent;
using HomeBlaze.Abstractions;
using Namotion.Devices.Wallbox.Model;
using Namotion.Devices.Wallbox.Tests.Testing;
using Namotion.Interceptor.Testing;
using Xunit;

namespace Namotion.Devices.Wallbox.Tests;

/// <summary>
/// The order of the requests of a charger: a status that was requested before a command must not look like its result, the sessions read holds
/// back no command, and a change of the serial number shows no value of the former charger and sends it no command.
/// </summary>
public class WallboxChargerRequestOrderTests
{
    [Theory]
    [InlineData("pause")]
    [InlineData("current")]
    [InlineData("lock")]
    [InlineData("reboot")]
    public async Task WhenAPollIsRunning_ThenACommandIsSentAfterIt(string command)
    {
        // Arrange
        var status = new PendingAnswer();
        var (charger, handler) = await TestCharger.CreateAnsweredAsync(status.RequestAsync);
        var poll = charger.PollAsync(CancellationToken.None);
        await status.Requested.WaitAsync(TestTimeouts.Default);

        // Act
        var sending = TestCharger.SendAsync(charger, command, CancellationToken.None);
        var requestsDuringPoll = GetRequests(handler);
        status.Set("""{"status_id":194}""");
        await poll.WaitAsync(TestTimeouts.Default);
        await sending.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(["GET"], requestsDuringPoll);
        Assert.Equal(3, GetRequests(handler).Length);
    }

    [Fact]
    public async Task WhenAPollFailsWhileACommandWaits_ThenTheFailureIsAppliedBeforeTheStatusOfTheCommand()
    {
        // Arrange
        var pollStatus = new PendingAnswer();
        var statusReads = 0;
        var (charger, _) = await TestCharger.CreateAnsweredAsync(() =>
            Interlocked.Increment(ref statusReads) == 1 ? pollStatus.RequestAsync() : Task.FromResult("""{"status_id":182}"""));
        var connectionChanges = new ConcurrentQueue<bool>();
        charger.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(WallboxCharger.IsConnected))
            {
                connectionChanges.Enqueue(charger.IsConnected);
            }
        };
        var poll = charger.PollAsync(CancellationToken.None);
        await pollStatus.Requested.WaitAsync(TestTimeouts.Default);
        var sending = charger.PauseChargingAsync(CancellationToken.None);

        // Act
        pollStatus.Fail(new HttpRequestException("No route to host."));
        var pollException = await Record.ExceptionAsync(() => poll.WaitAsync(TestTimeouts.Default));
        await sending.WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => connectionChanges.Count == 2);

        // Assert: the status of the command writes IsConnected after its other values.
        Assert.IsType<HttpRequestException>(pollException);
        Assert.Equal([false, true], connectionChanges);
        Assert.Equal((WallboxChargerStatus.Paused, ServiceStatus.Running, null), (charger.ChargerStatus, charger.Status, charger.StatusMessage));
    }

    [Fact]
    public async Task WhenAStatusIsRead_ThenLastUpdatedIsTheTimeAtWhichItWasRequested()
    {
        // Arrange
        var status = new PendingAnswer();
        var (charger, _) = TestCharger.Create(status.RequestAsync);
        var before = DateTimeOffset.UtcNow;
        var poll = charger.PollAsync(CancellationToken.None);
        await status.Requested.WaitAsync(TestTimeouts.Default);
        var requested = DateTimeOffset.UtcNow;

        // Act
        var duringPoll = charger.LastUpdated;
        status.Set("""{"status_id":194}""");
        await poll.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Null(duringPoll);
        Assert.InRange(charger.LastUpdated!.Value, before, requested);
    }

    [Fact]
    public async Task WhenTheStatusIsReadAfterACommand_ThenLastUpdatedIsSetUnlessItFails()
    {
        // Arrange
        var isFailing = false;
        var (charger, _) = await TestCharger.CreateAnsweredAsync(() => isFailing ? throw new HttpRequestException("No route to host.") : Task.FromResult("""{"status_id":194}"""));
        var lastUpdatedValues = new ConcurrentQueue<DateTimeOffset?>();
        charger.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(WallboxCharger.LastUpdated))
            {
                lastUpdatedValues.Enqueue(charger.LastUpdated);
            }
        };

        // Act: the poll returns once every status that was read before it is applied.
        var before = DateTimeOffset.UtcNow;
        await charger.PauseChargingAsync(CancellationToken.None);
        var after = DateTimeOffset.UtcNow;
        isFailing = true;
        await charger.ResumeChargingAsync(CancellationToken.None);
        isFailing = false;
        await charger.PollAsync(CancellationToken.None);

        // Assert
        Assert.Equal(2, lastUpdatedValues.Count);
        Assert.InRange(lastUpdatedValues.First()!.Value, before, after);
        Assert.Equal(charger.LastUpdated, lastUpdatedValues.Last());
    }

    [Fact]
    public async Task WhenTheSessionsAreRead_ThenACommandDoesNotWaitForThem()
    {
        // Arrange
        var sessions = new PendingAnswer();
        var (charger, handler) = await TestCharger.CreateAnsweredAsync(
            () => Task.FromResult("""{"status_id":194,"added_energy":1.5,"config_data":{"group_id":1,"charger_id":2}}"""),
            sessions.RequestAsync);
        var poll = charger.PollAsync(CancellationToken.None);
        await sessions.Requested.WaitAsync(TestTimeouts.Default);

        // Act
        await charger.PauseChargingAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        var isPolling = !poll.IsCompleted;
        var requests = GetRequests(handler);
        sessions.Set("""{"data":[{"attributes":{"energy":2000}}]}""");
        await poll.WaitAsync(TestTimeouts.Default);

        // Assert: the thread that applies the status of the command can also apply the total of the poll.
        Assert.True(isPolling);
        Assert.Equal(["GET", "GET", "POST", "GET"], requests);
        await AsyncTestHelpers.WaitUntilAsync(() => charger.TotalConsumedEnergy == CountSessionsReads(handler) * 2000m + 1500m);
    }

    [Fact]
    public async Task WhenACommandReadsAStatusWhileTheSessionsAreRead_ThenTheTotalEnergyTakesTheCurrentSessionFromTheNewerStatus()
    {
        // Arrange
        var sessions = new PendingAnswer();
        var status = """{"status_id":194,"added_energy":10,"config_data":{"group_id":1,"charger_id":2}}""";
        var (charger, handler) = await TestCharger.CreateAnsweredAsync(
            () => Task.FromResult(status),
            sessions.RequestAsync);
        var poll = charger.PollAsync(CancellationToken.None);
        await sessions.Requested.WaitAsync(TestTimeouts.Default);
        status = """{"status_id":194,"added_energy":0.2,"config_data":{"group_id":1,"charger_id":2}}""";

        // Act
        await charger.PauseChargingAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => charger.Session.AddedEnergy == 200m);
        sessions.Set("""{"data":[{"attributes":{"energy":2000}}]}""");
        await poll.WaitAsync(TestTimeouts.Default);

        // Assert: the thread that applies the status of the command can also apply the total of the poll.
        await AsyncTestHelpers.WaitUntilAsync(() => charger.TotalConsumedEnergy == CountSessionsReads(handler) * 2000m + 200m);
    }

    [Fact]
    public async Task WhenTheSerialNumberChanges_ThenTheValuesOfTheFormerChargerAreClearedWithoutAnOfflineState()
    {
        // Arrange
        var (charger, _) = TestCharger.Create(() => Task.FromResult(
            """{"status_id":182,"max_available_power":16,"charging_power":2.3,"current_mode":1,"config_data":{"group_id":1,"charger_id":2,"max_charging_current":6}}"""));
        await charger.PollAsync(CancellationToken.None);
        var before = (charger.IsPaused, charger.ChargingCurrentLimit, charger.ChargingCurrent);
        var changes = new List<(string? PropertyName, object? Value)>();
        charger.PropertyChanged += (_, change) => changes.Add(change.PropertyName switch
        {
            nameof(WallboxCharger.ChargerStatus) => (change.PropertyName, charger.ChargerStatus),
            nameof(WallboxCharger.StatusMessage) => (change.PropertyName, charger.StatusMessage),
            nameof(WallboxCharger.ChargingCurrent) => (change.PropertyName, charger.ChargingCurrent),
            _ => (change.PropertyName, null)
        });

        // Act
        charger.SerialNumber = "670000";

        // Assert
        Assert.Equal((true, 6m, 10m), before);
        Assert.Equal(
            (null, false, null, null, null, null),
            (charger.LastUpdated, charger.IsConnected, charger.IsPluggedIn, charger.IsPaused, charger.ChargingCurrentLimit, charger.TotalConsumedEnergy));
        Assert.Equal((WallboxChargerStatus.Unknown, null), (charger.ChargerStatus, charger.ChargingCurrent));
        Assert.Contains((nameof(WallboxCharger.ChargerStatus), (object?)WallboxChargerStatus.Unknown), changes);
        Assert.DoesNotContain((nameof(WallboxCharger.ChargerStatus), (object?)WallboxChargerStatus.Disconnected), changes);
        Assert.DoesNotContain((nameof(WallboxCharger.StatusMessage), (object?)"Charger is offline"), changes);
        Assert.DoesNotContain((nameof(WallboxCharger.ChargingCurrent), (object?)0m), changes);
    }

    [Fact]
    public async Task WhenTheSameSerialNumberIsSet_ThenTheValuesStay()
    {
        // Arrange
        var (charger, handler) = await TestCharger.CreateAnsweredAsync(() => Task.FromResult("""{"status_id":194}"""));
        var before = (charger.LastUpdated, charger.IsConnected, charger.IsPluggedIn, charger.ChargerStatus);
        var changes = new ConcurrentQueue<string?>();
        charger.PropertyChanged += (_, change) => changes.Enqueue(change.PropertyName);

        // Act
        charger.SerialNumber = TestCharger.SerialNumber;
        var changesOfTheNumber = changes.ToArray();
        await charger.PauseChargingAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert: the charger also still counts as answered.
        Assert.NotNull(before.LastUpdated);
        Assert.Equal((true, true, WallboxChargerStatus.Charging), (before.IsConnected, before.IsPluggedIn, before.ChargerStatus));
        Assert.Empty(changesOfTheNumber);
        Assert.Equal(["POST", "GET"], GetRequests(handler));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenTheSerialNumberChangesWhileAStatusIsRead_ThenTheValuesAreClearedAndThatStatusIsNotApplied(bool isChangedBack)
    {
        // Arrange
        var status = new PendingAnswer();
        var (charger, _) = await TestCharger.CreateAnsweredAsync(status.RequestAsync);
        var poll = charger.PollAsync(CancellationToken.None);
        await status.Requested.WaitAsync(TestTimeouts.Default);

        // Act: the status was requested before the change, so it can be older than what was configured in between.
        charger.SerialNumber = "670000";
        if (isChangedBack)
        {
            charger.SerialNumber = TestCharger.SerialNumber;
        }

        var afterChange = (charger.LastUpdated, charger.IsConnected, charger.IsPluggedIn);
        status.Set("""{"status_id":194}""");
        await poll.WaitAsync(TestTimeouts.Default);
        var sendException = await Record.ExceptionAsync(() => charger.PauseChargingAsync(CancellationToken.None));

        // Assert
        Assert.Equal((null, false, null), afterChange);
        Assert.Equal((null, false, null), (charger.LastUpdated, charger.IsConnected, charger.IsPluggedIn));
        Assert.Contains($"{charger.SerialNumber} has not answered yet", Assert.IsType<InvalidOperationException>(sendException).Message);
    }

    [Fact]
    public async Task WhenAChangeObserverOfTheSerialNumberSendsACommand_ThenItIsRefusedAndNothingIsSent()
    {
        // Arrange
        var (charger, handler) = await TestCharger.CreateAnsweredAsync(() => Task.FromResult("""{"status_id":194}"""));
        Exception? exception = null;
        using var subscription = TestCharger.ObserveChanges(charger, change =>
        {
            if (change.Property.Name == nameof(WallboxCharger.SerialNumber))
            {
                exception = Record.Exception(() => charger.PauseChargingAsync(CancellationToken.None).GetAwaiter().GetResult());
            }
        });

        // Act: the observer runs after the number is stored and before the setter returns.
        charger.SerialNumber = "670000";

        // Assert
        Assert.Contains($"{TestCharger.SerialNumber} has not answered yet", Assert.IsType<InvalidOperationException>(exception).Message);
        Assert.Empty(GetRequests(handler));
    }

    [Fact]
    public async Task WhenTheWriteOfTheSerialNumberIsRejected_ThenTheFormerNumberStaysAndTakesCommandsAgainAfterTheNextPoll()
    {
        // Arrange
        var (charger, handler) = await TestCharger.CreateAnsweredAsync(() => Task.FromResult("""{"status_id":194}"""));
        FailingPropertyWrite.Attach(charger, nameof(WallboxCharger.SerialNumber), failsAfterStore: false);

        // Act
        var writeException = Record.Exception(() => charger.SerialNumber = "670000");
        var lastUpdatedAfterRejection = charger.LastUpdated;
        var refusal = await Record.ExceptionAsync(() => charger.PauseChargingAsync(CancellationToken.None));
        await charger.PollAsync(CancellationToken.None);
        await charger.PauseChargingAsync(CancellationToken.None);

        // Assert
        Assert.IsType<InvalidOperationException>(writeException);
        Assert.Equal(TestCharger.SerialNumber, charger.SerialNumber);
        Assert.NotNull(lastUpdatedAfterRejection);
        Assert.Contains($"{TestCharger.SerialNumber} has not answered yet", Assert.IsType<InvalidOperationException>(refusal).Message);
        Assert.Equal(["GET", "POST", "GET"], GetRequests(handler));
        Assert.All(TestCharger.GetRequestsWithoutSignIn(handler), request => Assert.Contains($"/{TestCharger.SerialNumber}", request));
    }

    [Fact]
    public async Task WhenTheWriteOfTheSerialNumberFailsAfterTheNumberIsStored_ThenTheNextPollReadsTheNewCharger()
    {
        // Arrange
        var (charger, handler) = await TestCharger.CreateAnsweredAsync(() => Task.FromResult("""{"status_id":194}"""));
        FailingPropertyWrite.Attach(charger, nameof(WallboxCharger.SerialNumber), failsAfterStore: true);

        // Act
        var writeException = Record.Exception(() => charger.SerialNumber = "670000");
        await charger.PollAsync(CancellationToken.None);
        await charger.PauseChargingAsync(CancellationToken.None);

        // Assert
        Assert.IsType<InvalidOperationException>(writeException);
        Assert.Equal("670000", charger.SerialNumber);
        Assert.Equal(["GET", "POST", "GET"], GetRequests(handler));
        Assert.All(TestCharger.GetRequestsWithoutSignIn(handler), request => Assert.Contains("/670000", request));
    }

    [Fact]
    public async Task WhenTheWriteOfTheSerialNumberFailsAfterTheStoreAndAPollRunsWithoutClient_ThenTheFormerChargerIsNotShown()
    {
        // Arrange
        var (charger, handler) = await TestCharger.CreateAnsweredAsync(() => Task.FromResult("""{"status_id":194}"""));
        FailingPropertyWrite.Attach(charger, nameof(WallboxCharger.SerialNumber), failsAfterStore: true);
        var writeException = Record.Exception(() => charger.SerialNumber = "670000");
        charger.SetClient(null);
        var requestsBeforePoll = GetRequests(handler);

        // Act
        await charger.PollAsync(CancellationToken.None);
        var refusal = await Record.ExceptionAsync(() => charger.PauseChargingAsync(CancellationToken.None));

        // Assert
        Assert.IsType<InvalidOperationException>(writeException);
        Assert.Equal((null, false, null), (charger.LastUpdated, charger.IsConnected, charger.IsPluggedIn));
        Assert.Contains("670000 has not answered yet", Assert.IsType<InvalidOperationException>(refusal).Message);
        Assert.Equal(requestsBeforePoll, GetRequests(handler));
    }

    [Fact]
    public async Task WhenAPollWaitsForTheRequestLockWhileTheWriteOfTheSerialNumberFailsAfterTheStore_ThenTheFormerChargerIsNotShownAndACommandIsRefused()
    {
        // Arrange: the command holds the request lock until it is answered, so the poll has compared the numbers before the write and waits.
        var answer = new PendingAnswer();
        var (charger, handler) = await TestCharger.CreateAnsweredAsync(() => Task.FromResult("""{"status_id":194}"""), sendCommand: answer.RequestAsync);
        var sending = charger.PauseChargingAsync(CancellationToken.None);
        await answer.Requested.WaitAsync(TestTimeouts.Default);
        var poll = charger.PollAsync(CancellationToken.None);
        FailingPropertyWrite.Attach(charger, nameof(WallboxCharger.SerialNumber), failsAfterStore: true);

        // Act: the command fails, so that it reads no status and only the poll reads one, of the number that it takes after the write.
        var writeException = Record.Exception(() => charger.SerialNumber = "670000");
        answer.Fail(new HttpRequestException("No route to host."));
        var sendException = await Record.ExceptionAsync(() => sending.WaitAsync(TestTimeouts.Default));
        await poll.WaitAsync(TestTimeouts.Default);
        var requestsBeforeRefusal = TestCharger.GetRequestsWithoutSignIn(handler);
        var refusal = await Record.ExceptionAsync(() => charger.PauseChargingAsync(CancellationToken.None));

        // Assert
        Assert.IsType<InvalidOperationException>(writeException);
        Assert.IsType<InvalidOperationException>(sendException);
        Assert.EndsWith($"chargers/status/{TestCharger.SerialNumber}", requestsBeforeRefusal[^1], StringComparison.Ordinal);
        Assert.Equal((null, false, null), (charger.LastUpdated, charger.IsConnected, charger.IsPluggedIn));
        Assert.Contains("670000 has not answered yet", Assert.IsType<InvalidOperationException>(refusal).Message);
        Assert.Equal(requestsBeforeRefusal, TestCharger.GetRequestsWithoutSignIn(handler));
    }

    [Fact]
    public async Task WhenTheFormerChargerAnswersDuringAWriteOfTheSerialNumberThatFailsAfterTheStore_ThenACommandIsRefused()
    {
        // Arrange: the poll runs after the generation was counted up for the write, and before the number is stored.
        var (charger, handler) = await TestCharger.CreateAnsweredAsync(() => Task.FromResult("""{"status_id":194}"""));
        var serialNumberWrite = PropertyWriteHook.Attach(charger, nameof(WallboxCharger.SerialNumber));
        FailingPropertyWrite.Attach(charger, nameof(WallboxCharger.SerialNumber), failsAfterStore: true);
        serialNumberWrite.RunBeforeNextWrite(() => TestCharger.PollOnDedicatedThreadAsync(charger).GetAwaiter().GetResult());

        // Act
        var writeException = await Record.ExceptionAsync(() => DedicatedThreadTestHelpers
            .RunOnDedicatedThreadAsync(() => charger.SerialNumber = "670000", "write")
            .WaitAsync(TestTimeouts.Default));
        var refusal = await Record.ExceptionAsync(() => charger.PauseChargingAsync(CancellationToken.None));

        // Assert
        Assert.IsType<InvalidOperationException>(writeException);
        Assert.Equal(["GET"], GetRequests(handler));
        Assert.Contains(
            $"for the charger {TestCharger.SerialNumber} and another one is configured now",
            Assert.IsType<InvalidOperationException>(refusal).Message);
    }

    [Fact]
    public async Task WhenAPollPublishesTheNewNumberAndItsChargerAnswersBeforeTheChangeHookOfTheWrite_ThenItsValuesStayAndItTakesCommands()
    {
        // Arrange: the poll runs after the number is stored and before the write returns.
        var (charger, handler) = await TestCharger.CreateAnsweredAsync(() => Task.FromResult("""{"status_id":194}"""));
        var serialNumberWrite = PropertyWriteHook.Attach(charger, nameof(WallboxCharger.SerialNumber));
        serialNumberWrite.RunAfterNextWrite(() => TestCharger.PollOnDedicatedThreadAsync(charger).GetAwaiter().GetResult());

        // Act
        await DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() => charger.SerialNumber = "670000", "write").WaitAsync(TestTimeouts.Default);
        await charger.PauseChargingAsync(CancellationToken.None);

        // Assert
        Assert.Equal((true, true), (charger.IsConnected, charger.IsPluggedIn));
        Assert.NotNull(charger.LastUpdated);
        Assert.Equal(["GET", "POST", "GET"], GetRequests(handler));
        Assert.All(TestCharger.GetRequestsWithoutSignIn(handler), request => Assert.Contains("/670000", request));
    }

    [Fact]
    public async Task WhenAnotherWriteOfTheSerialNumberCompletesBeforeTheChangeHookOfTheFirst_ThenTheLastStoredNumberRefusesCommandsUntilItAnswers()
    {
        // Arrange: the second write runs completely after the first has stored its number and before the change hook of the first runs.
        var (charger, handler) = await TestCharger.CreateAnsweredAsync(() => Task.FromResult("""{"status_id":194}"""));
        var serialNumberWrite = PropertyWriteHook.Attach(charger, nameof(WallboxCharger.SerialNumber));
        serialNumberWrite.RunAfterNextWrite(() => DedicatedThreadTestHelpers
            .RunOnDedicatedThreadAsync(() => charger.SerialNumber = "670002", "second write")
            .WaitAsync(TestTimeouts.Default)
            .GetAwaiter()
            .GetResult());

        // Act
        await DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() => charger.SerialNumber = "670001", "first write").WaitAsync(TestTimeouts.Default);
        var refusal = await Record.ExceptionAsync(() => charger.PauseChargingAsync(CancellationToken.None));
        var requestsOfRefusal = GetRequests(handler);
        await charger.PollAsync(CancellationToken.None);
        await charger.PauseChargingAsync(CancellationToken.None);

        // Assert
        Assert.Equal("670002", charger.SerialNumber);
        Assert.Contains("670002 has not answered yet", Assert.IsType<InvalidOperationException>(refusal).Message);
        Assert.Empty(requestsOfRefusal);
        Assert.Equal(["GET", "POST", "GET"], GetRequests(handler));
        Assert.All(TestCharger.GetRequestsWithoutSignIn(handler), request => Assert.Contains("/670002", request));
    }

    [Fact]
    public async Task WhenTheSerialNumberChangesWhileTheSessionsAreRead_ThenTheyStayWithTheFormerCharger()
    {
        // Arrange
        var formerSessions = new PendingAnswer();
        var readSessions = formerSessions.RequestAsync;
        var (charger, handler) = TestCharger.Create(
            () => Task.FromResult("""{"status_id":194,"config_data":{"group_id":1,"charger_id":2}}"""),
            () => readSessions());
        var poll = charger.PollAsync(CancellationToken.None);
        await formerSessions.Requested.WaitAsync(TestTimeouts.Default);

        // Act
        charger.SerialNumber = "670000";
        formerSessions.Set("""{"data":[{"attributes":{"energy":1000}}]}""");
        await poll.WaitAsync(TestTimeouts.Default);
        var totalAfterFormerSessions = charger.TotalConsumedEnergy;
        var formerSessionsReads = CountSessionsReads(handler);

        readSessions = () => Task.FromResult("""{"data":[{"attributes":{"energy":5000}}]}""");
        await charger.PollAsync(CancellationToken.None);

        // Assert
        Assert.Null(totalAfterFormerSessions);
        Assert.Equal((CountSessionsReads(handler) - formerSessionsReads) * 5000m, charger.TotalConsumedEnergy);
    }

    [Fact]
    public async Task WhenTheSerialNumberChangesAndBackWhileTheSessionsAreRead_ThenTheirEnergyIsShownWithTheNextStatus()
    {
        // Arrange
        var sessions = new PendingAnswer();
        var (charger, handler) = TestCharger.Create(
            () => Task.FromResult("""{"status_id":194,"config_data":{"group_id":1,"charger_id":2}}"""),
            sessions.RequestAsync);
        var poll = charger.PollAsync(CancellationToken.None);
        await sessions.Requested.WaitAsync(TestTimeouts.Default);

        // Act: the next poll does not read the sessions again, because they were read just before.
        charger.SerialNumber = "670000";
        charger.SerialNumber = TestCharger.SerialNumber;
        sessions.Set("""{"data":[{"attributes":{"energy":1000}}]}""");
        await poll.WaitAsync(TestTimeouts.Default);
        var totalBeforeStatus = charger.TotalConsumedEnergy;
        var sessionsReads = CountSessionsReads(handler);
        await charger.PollAsync(CancellationToken.None);

        // Assert
        Assert.Null(totalBeforeStatus);
        Assert.Equal(sessionsReads, CountSessionsReads(handler));
        Assert.Equal(sessionsReads * 1000m, charger.TotalConsumedEnergy);
    }

    [Fact]
    public async Task WhenTheSerialNumberChangesWhileTheTotalEnergyIsWritten_ThenTheTotalIsClearedAfterIt()
    {
        // Arrange
        var (charger, _) = TestCharger.Create(
            () => Task.FromResult("""{"status_id":194,"config_data":{"group_id":1,"charger_id":2}}"""),
            () => Task.FromResult("""{"data":[{"attributes":{"energy":1000}}]}"""));
        decimal? totalAtChange = null;
        charger.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(WallboxCharger.TotalConsumedEnergy) && charger.TotalConsumedEnergy is { } total && totalAtChange is null)
            {
                totalAtChange = total;
                charger.SerialNumber = "670000";
            }
        };

        // Act: the observer runs on the thread that writes the total of the sessions.
        await TestCharger.PollOnDedicatedThreadAsync(charger);

        // Assert
        Assert.NotNull(totalAtChange);
        Assert.Equal("670000", charger.SerialNumber);
        Assert.Equal((null, null), (charger.TotalConsumedEnergy, charger.LastUpdated));
    }

    [Fact]
    public async Task WhenThePollIsCanceledWhileTheSessionsAreRead_ThenItIsCanceled()
    {
        // Arrange
        var sessions = new PendingAnswer();
        var (charger, _) = TestCharger.Create(
            () => Task.FromResult("""{"status_id":194,"config_data":{"group_id":1,"charger_id":2}}"""),
            sessions.RequestAsync);
        using var cancellation = new CancellationTokenSource();
        var poll = charger.PollAsync(cancellation.Token);
        await sessions.Requested.WaitAsync(TestTimeouts.Default);

        // Act
        await cancellation.CancelAsync();
        sessions.Set("""{"data":[{"attributes":{"energy":1000}}]}""");

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => poll.WaitAsync(TestTimeouts.Default));
    }

    [Theory]
    [InlineData("pause", false)]
    [InlineData("resume", false)]
    [InlineData("current", false)]
    [InlineData("lock", false)]
    [InlineData("price", false)]
    [InlineData("reboot", false)]
    [InlineData("pause", true)]
    public async Task WhenTheSerialNumberChangesWhileACommandWaits_ThenTheCommandIsRefused(string command, bool isChangedBack)
    {
        // Arrange
        var status = new PendingAnswer();
        var (charger, handler) = await TestCharger.CreateAnsweredAsync(status.RequestAsync);
        var poll = charger.PollAsync(CancellationToken.None);
        await status.Requested.WaitAsync(TestTimeouts.Default);
        var sending = TestCharger.SendAsync(charger, command, CancellationToken.None);

        // Act: the status of the poll was requested before the change, so the charger has not answered since then.
        charger.SerialNumber = "670000";
        if (isChangedBack)
        {
            charger.SerialNumber = TestCharger.SerialNumber;
        }

        status.Set("""{"status_id":194}""");
        await poll.WaitAsync(TestTimeouts.Default);
        var exception = await Record.ExceptionAsync(() => sending.WaitAsync(TestTimeouts.Default));

        // Assert
        Assert.Contains(
            isChangedBack ? $"{TestCharger.SerialNumber} has not answered yet" : $"for the charger {TestCharger.SerialNumber} and another one is configured now",
            Assert.IsType<InvalidOperationException>(exception).Message);
        Assert.Equal(["GET"], GetRequests(handler));
        Assert.Equal((null, null), (charger.LastUpdated, charger.IsPluggedIn));
    }

    [Theory]
    [InlineData("pause", false)]
    [InlineData("resume", false)]
    [InlineData("current", false)]
    [InlineData("lock", false)]
    [InlineData("pause", true)]
    [InlineData("resume", true)]
    [InlineData("current", true)]
    [InlineData("reboot", true)]
    public async Task WhenTheChargerHasNotAnsweredToItsSerialNumber_ThenTheCommandIsRefusedUntilItAnswers(string command, bool hasFormerAnswered)
    {
        // Arrange: whoever sends the command can have decided it for the former charger a moment ago.
        Func<Task<string>> readStatus = () => Task.FromResult("""{"status_id":194}""");
        var (charger, handler) = hasFormerAnswered ? await TestCharger.CreateAnsweredAsync(readStatus) : TestCharger.Create(readStatus);
        charger.SerialNumber = "670000";

        // Act
        var refusal = await Record.ExceptionAsync(() => TestCharger.SendAsync(charger, command, CancellationToken.None));
        var requestsOfRefusal = GetRequests(handler);
        await charger.PollAsync(CancellationToken.None);
        await TestCharger.SendAsync(charger, command, CancellationToken.None);

        // Assert
        Assert.Contains("670000 has not answered yet", Assert.IsType<InvalidOperationException>(refusal).Message);
        Assert.Empty(requestsOfRefusal);
        Assert.Equal(3, GetRequests(handler).Length);
    }

    [Fact]
    public async Task WhenTheSerialNumberChangesWhileACommandIsSent_ThenItReachesTheFormerCharger()
    {
        // Arrange: the former charger charges, and the new one has no vehicle.
        var answer = new PendingAnswer();
        var status = """{"status_id":194}""";
        var (charger, handler) = await TestCharger.CreateAnsweredAsync(() => Task.FromResult(status), sendCommand: answer.RequestAsync);
        var changes = new ConcurrentQueue<(bool HasLastUpdated, bool? IsPluggedIn)>();
        charger.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName is nameof(WallboxCharger.LastUpdated) or nameof(WallboxCharger.IsPluggedIn))
            {
                changes.Enqueue((charger.LastUpdated is not null, charger.IsPluggedIn));
            }
        };

        // Act: the poll returns once every status that was read before it is applied or dropped.
        var sending = charger.ResumeChargingAsync(CancellationToken.None);
        await answer.Requested.WaitAsync(TestTimeouts.Default);
        charger.SerialNumber = "670000";
        answer.Set("{}");
        await sending.WaitAsync(TestTimeouts.Default);
        status = """{"status_id":161}""";
        await charger.PollAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Contains($"chargers/{TestCharger.SerialNumber}/remote-action", Assert.Single(handler.Requests, request => request.StartsWith("POST", StringComparison.Ordinal)));
        Assert.Contains(handler.Requests, request => request.EndsWith($"chargers/status/{TestCharger.SerialNumber}", StringComparison.Ordinal));
        Assert.Equal([(false, true), (false, null), (false, false), (true, false)], changes);
    }

    // The sessions read sends one request per year, so an expected total from the requests holds also when the year changes during the test.
    private static int CountSessionsReads(StubHandler handler) =>
        handler.Requests.Count(request => request.Contains("/charger-charging-sessions", StringComparison.Ordinal));

    // Without the sign in, only the methods of the requests.
    private static string[] GetRequests(StubHandler handler) =>
        [.. TestCharger.GetRequestsWithoutSignIn(handler).Select(request => request.Split(' ')[0])];
}
