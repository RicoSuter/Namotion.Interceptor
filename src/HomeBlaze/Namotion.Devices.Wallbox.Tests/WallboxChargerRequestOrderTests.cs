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
        var statusRequested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var status = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (charger, handler) = await TestCharger.CreateAnsweredAsync(() =>
        {
            statusRequested.TrySetResult();
            return status.Task;
        });
        var poll = charger.PollAsync(CancellationToken.None);
        await statusRequested.Task.WaitAsync(TestTimeouts.Default);

        // Act
        var sending = TestCharger.SendAsync(charger, command, CancellationToken.None);
        var requestsDuringPoll = GetRequests(handler);
        status.SetResult("""{"status_id":194}""");
        await poll.WaitAsync(TestTimeouts.Default);
        await sending.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(["GET"], requestsDuringPoll);
        Assert.Equal(3, GetRequests(handler).Length);
    }

    [Fact]
    public async Task WhenAStatusIsRead_ThenLastUpdatedIsTheTimeAtWhichItWasRequested()
    {
        // Arrange
        var status = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (charger, _) = TestCharger.Create(() => status.Task);
        var before = DateTimeOffset.UtcNow;
        var poll = charger.PollAsync(CancellationToken.None);
        var requested = DateTimeOffset.UtcNow;

        // Act
        var duringPoll = charger.LastUpdated;
        status.SetResult("""{"status_id":194}""");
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

        // Act
        var before = DateTimeOffset.UtcNow;
        await charger.PauseChargingAsync(CancellationToken.None);
        var after = DateTimeOffset.UtcNow;
        var first = charger.LastUpdated;
        isFailing = true;
        await charger.ResumeChargingAsync(CancellationToken.None);

        // Assert
        Assert.InRange(first!.Value, before, after);
        Assert.Equal(first, charger.LastUpdated);
    }

    [Fact]
    public async Task WhenTheSessionsAreRead_ThenACommandDoesNotWaitForThem()
    {
        // Arrange
        var sessionsRequested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sessions = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (charger, handler) = await TestCharger.CreateAnsweredAsync(
            () => Task.FromResult("""{"status_id":194,"added_energy":1.5,"config_data":{"group_id":1,"charger_id":2}}"""),
            () =>
            {
                sessionsRequested.TrySetResult();
                return sessions.Task;
            });
        var poll = charger.PollAsync(CancellationToken.None);
        await sessionsRequested.Task.WaitAsync(TestTimeouts.Default);

        // Act
        await charger.PauseChargingAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        var isPolling = !poll.IsCompleted;
        var requests = GetRequests(handler);
        sessions.SetResult("""{"data":[{"attributes":{"energy":2000}}]}""");
        await poll.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.True(isPolling);
        Assert.Equal(["GET", "GET", "POST", "GET"], requests);
        Assert.Equal(CountSessionsReads(handler) * 2000m + 1500m, charger.TotalConsumedEnergy);
    }

    [Fact]
    public async Task WhenACommandReadsAStatusWhileTheSessionsAreRead_ThenTheTotalEnergyTakesTheCurrentSessionFromTheNewerStatus()
    {
        // Arrange
        var sessionsRequested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sessions = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var status = """{"status_id":194,"added_energy":10,"config_data":{"group_id":1,"charger_id":2}}""";
        var (charger, handler) = await TestCharger.CreateAnsweredAsync(
            () => Task.FromResult(status),
            () =>
            {
                sessionsRequested.TrySetResult();
                return sessions.Task;
            });
        var poll = charger.PollAsync(CancellationToken.None);
        await sessionsRequested.Task.WaitAsync(TestTimeouts.Default);
        status = """{"status_id":194,"added_energy":0.2,"config_data":{"group_id":1,"charger_id":2}}""";

        // Act
        await charger.PauseChargingAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        sessions.SetResult("""{"data":[{"attributes":{"energy":2000}}]}""");
        await poll.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(CountSessionsReads(handler) * 2000m + 200m, charger.TotalConsumedEnergy);
    }

    [Fact]
    public async Task WhenTheSerialNumberChanges_ThenTheValuesOfTheFormerChargerAreCleared()
    {
        // Arrange
        var (charger, _) = TestCharger.Create(
            () => Task.FromResult("""{"status_id":182,"max_available_power":16,"config_data":{"group_id":1,"charger_id":2,"max_charging_current":6}}"""));
        await charger.PollAsync(CancellationToken.None);
        var before = (charger.IsPaused, charger.ChargingCurrentLimit);

        // Act
        charger.SerialNumber = "670000";

        // Assert
        Assert.Equal((true, 6m), before);
        Assert.Equal(
            (null, false, null, null, null, null),
            (charger.LastUpdated, charger.IsConnected, charger.IsPluggedIn, charger.IsPaused, charger.ChargingCurrentLimit, charger.TotalConsumedEnergy));
        Assert.Equal((WallboxChargerStatus.Unknown, null), (charger.ChargerStatus, charger.ChargingCurrent));
    }

    [Fact]
    public async Task WhenTheSerialNumberChanges_ThenNoOfflineStateIsPublishedMeanwhile()
    {
        // Arrange
        var (charger, _) = TestCharger.Create(() => Task.FromResult("""{"status_id":194,"charging_power":2.3,"current_mode":1}"""));
        await charger.PollAsync(CancellationToken.None);
        var currentBefore = charger.ChargingCurrent;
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
        Assert.Equal(10m, currentBefore);
        Assert.Contains((nameof(WallboxCharger.ChargerStatus), (object?)WallboxChargerStatus.Unknown), changes);
        Assert.DoesNotContain((nameof(WallboxCharger.ChargerStatus), (object?)WallboxChargerStatus.Disconnected), changes);
        Assert.DoesNotContain((nameof(WallboxCharger.StatusMessage), (object?)"Charger is offline"), changes);
        Assert.DoesNotContain((nameof(WallboxCharger.ChargingCurrent), (object?)0m), changes);
    }

    [Fact]
    public async Task WhenTheSerialNumberChangesAndBackWhileAStatusIsRead_ThenThatStatusIsNotShown()
    {
        // Arrange
        var status = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (charger, _) = TestCharger.Create(() => status.Task);
        var poll = charger.PollAsync(CancellationToken.None);

        // Act: the status was requested before the change, so it can be older than what was configured in between.
        charger.SerialNumber = "670000";
        charger.SerialNumber = TestCharger.SerialNumber;
        status.SetResult("""{"status_id":194}""");
        await poll.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal((null, null), (charger.LastUpdated, charger.IsPluggedIn));
    }

    [Fact]
    public async Task WhenTheSerialNumberChangesWhileAStatusIsRead_ThenTheValuesAreClearedAndThatStatusIsNotApplied()
    {
        // Arrange
        var status = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (charger, _) = await TestCharger.CreateAnsweredAsync(() => status.Task);
        var poll = charger.PollAsync(CancellationToken.None);

        // Act
        charger.SerialNumber = "670000";
        var afterChange = (charger.LastUpdated, charger.IsConnected, charger.IsPluggedIn);
        status.SetResult("""{"status_id":194}""");
        await poll.WaitAsync(TestTimeouts.Default);
        var sendException = await Record.ExceptionAsync(() => charger.PauseChargingAsync(CancellationToken.None));

        // Assert
        Assert.Equal((null, false, null), afterChange);
        Assert.Equal((null, false, null), (charger.LastUpdated, charger.IsConnected, charger.IsPluggedIn));
        Assert.Contains("670000 has not answered yet", Assert.IsType<InvalidOperationException>(sendException).Message);
    }

    [Fact]
    public async Task WhenTheSerialNumberChangesWhileTheSessionsAreRead_ThenTheyStayWithTheFormerCharger()
    {
        // Arrange
        var sessionsRequested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var formerSessions = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var sessions = formerSessions.Task;
        var (charger, handler) = TestCharger.Create(
            () => Task.FromResult("""{"status_id":194,"config_data":{"group_id":1,"charger_id":2}}"""),
            () =>
            {
                sessionsRequested.TrySetResult();
                return sessions;
            });
        var poll = charger.PollAsync(CancellationToken.None);
        await sessionsRequested.Task.WaitAsync(TestTimeouts.Default);

        // Act
        charger.SerialNumber = "670000";
        formerSessions.SetResult("""{"data":[{"attributes":{"energy":1000}}]}""");
        await poll.WaitAsync(TestTimeouts.Default);
        var totalAfterFormerSessions = charger.TotalConsumedEnergy;
        var formerSessionsReads = CountSessionsReads(handler);

        sessions = Task.FromResult("""{"data":[{"attributes":{"energy":5000}}]}""");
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
        await charger.PollAsync(CancellationToken.None);

        // Assert
        Assert.NotNull(totalAtChange);
        Assert.Equal("670000", charger.SerialNumber);
        Assert.Equal((null, null), (charger.TotalConsumedEnergy, charger.LastUpdated));
    }

    [Fact]
    public async Task WhenThePollIsCanceledWhileTheSessionsAreRead_ThenItIsCanceled()
    {
        // Arrange
        var sessionsRequested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sessions = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (charger, _) = TestCharger.Create(
            () => Task.FromResult("""{"status_id":194,"config_data":{"group_id":1,"charger_id":2}}"""),
            () =>
            {
                sessionsRequested.TrySetResult();
                return sessions.Task;
            });
        using var cancellation = new CancellationTokenSource();
        var poll = charger.PollAsync(cancellation.Token);
        await sessionsRequested.Task.WaitAsync(TestTimeouts.Default);

        // Act
        await cancellation.CancelAsync();
        sessions.SetResult("""{"data":[{"attributes":{"energy":1000}}]}""");

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => poll.WaitAsync(TestTimeouts.Default));
    }

    [Theory]
    [InlineData("pause")]
    [InlineData("resume")]
    [InlineData("current")]
    [InlineData("lock")]
    [InlineData("price")]
    [InlineData("reboot")]
    public async Task WhenTheSerialNumberChangesWhileACommandWaits_ThenTheCommandIsRefused(string command)
    {
        // Arrange
        var status = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (charger, handler) = await TestCharger.CreateAnsweredAsync(() => status.Task);
        var poll = charger.PollAsync(CancellationToken.None);
        var sending = TestCharger.SendAsync(charger, command, CancellationToken.None);

        // Act & Assert
        charger.SerialNumber = "670000";
        status.SetResult("""{"status_id":194}""");
        await poll.WaitAsync(TestTimeouts.Default);
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => sending.WaitAsync(TestTimeouts.Default));
        Assert.Contains(TestCharger.SerialNumber, exception.Message);
        Assert.Equal(["GET"], GetRequests(handler));
        Assert.Equal((null, null), (charger.LastUpdated, charger.IsPluggedIn));
    }

    [Fact]
    public async Task WhenTheSerialNumberChangesAndBackWhileACommandWaits_ThenTheCommandIsRefused()
    {
        // Arrange
        var status = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (charger, handler) = await TestCharger.CreateAnsweredAsync(() => status.Task);
        var poll = charger.PollAsync(CancellationToken.None);
        var sending = charger.PauseChargingAsync(CancellationToken.None);

        // Act: the status of the poll was requested before the change, so the charger has not answered since then.
        charger.SerialNumber = "670000";
        charger.SerialNumber = TestCharger.SerialNumber;
        status.SetResult("""{"status_id":194}""");
        await poll.WaitAsync(TestTimeouts.Default);
        var exception = await Record.ExceptionAsync(() => sending.WaitAsync(TestTimeouts.Default));

        // Assert
        Assert.Contains($"{TestCharger.SerialNumber} has not answered yet", Assert.IsType<InvalidOperationException>(exception).Message);
        Assert.Equal(["GET"], GetRequests(handler));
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
        // Arrange: the cloud answers slowly.
        var answer = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (charger, handler) = await TestCharger.CreateAnsweredAsync(() => Task.FromResult("""{"status_id":194}"""), sendCommand: () => answer.Task);

        // Act
        var sending = charger.ResumeChargingAsync(CancellationToken.None);
        charger.SerialNumber = "670000";
        answer.SetResult("{}");
        await sending.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Contains($"chargers/{TestCharger.SerialNumber}/remote-action", Assert.Single(handler.Requests, request => request.StartsWith("POST", StringComparison.Ordinal)));
    }

    // The sessions read sends one request per year, so an expected total from the requests holds also when the year changes during the test.
    private static int CountSessionsReads(StubHandler handler) =>
        handler.Requests.Count(request => request.Contains("/charger-charging-sessions", StringComparison.Ordinal));

    // Without the sign in, only the methods of the requests.
    private static string[] GetRequests(StubHandler handler) =>
        [.. handler.Requests.Where(request => !request.Contains("signin")).Select(request => request.Split(' ')[0])];
}
