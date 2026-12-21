using Namotion.Devices.Wallbox.Model;
using Namotion.Devices.Wallbox.Tests.Testing;
using Xunit;

namespace Namotion.Devices.Wallbox.Tests;

/// <summary>A status that was requested before a command must not look like its result.</summary>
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
        var status = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (charger, handler) = await TestCharger.CreateAnsweredAsync(() => status.Task);
        var poll = charger.PollAsync(CancellationToken.None);

        // Act
        var sending = command switch
        {
            "pause" => charger.PauseChargingAsync(CancellationToken.None),
            "current" => charger.SetChargingCurrentLimitAsync(10, CancellationToken.None),
            "lock" => charger.LockAsync(CancellationToken.None),
            _ => charger.RebootAsync(CancellationToken.None)
        };
        var requestsDuringPoll = GetRequests(handler);
        status.SetResult("""{"status_id":194}""");
        await poll;
        await sending;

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
        await poll;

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
        await charger.PauseChargingAsync(CancellationToken.None);
        var first = charger.LastUpdated;
        isFailing = true;
        await charger.ResumeChargingAsync(CancellationToken.None);

        // Assert
        Assert.NotNull(first);
        Assert.Equal(first, charger.LastUpdated);
    }

    [Fact]
    public async Task WhenTheSessionsAreRead_ThenACommandDoesNotWaitForThem()
    {
        // Arrange
        var sessions = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (charger, handler) = await TestCharger.CreateAnsweredAsync(
            () => Task.FromResult("""{"status_id":194,"added_energy":1.5,"config_data":{"group_id":1,"charger_id":2}}"""), () => sessions.Task);
        var poll = charger.PollAsync(CancellationToken.None);

        // Act
        await charger.PauseChargingAsync(CancellationToken.None);
        var isPolling = !poll.IsCompleted;
        var requests = GetRequests(handler);
        sessions.SetResult("""{"data":[{"attributes":{"energy":2000}}]}""");
        await poll;

        // Assert
        Assert.True(isPolling);
        Assert.Equal(["GET", "GET", "POST", "GET"], requests);
        var years = DateTimeOffset.UtcNow.Year - 2019 + 1;
        Assert.Equal(years * 2000m + 1500m, charger.TotalConsumedEnergy);
    }

    [Fact]
    public async Task WhenACommandReadsAStatusWhileTheSessionsAreRead_ThenTheTotalEnergyTakesTheCurrentSessionFromTheNewerStatus()
    {
        // Arrange
        var sessionsRequested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sessions = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var status = """{"status_id":194,"added_energy":10,"config_data":{"group_id":1,"charger_id":2}}""";
        var (charger, _) = await TestCharger.CreateAnsweredAsync(
            () => Task.FromResult(status),
            () =>
            {
                sessionsRequested.TrySetResult();
                return sessions.Task;
            });
        var poll = charger.PollAsync(CancellationToken.None);
        await sessionsRequested.Task;
        status = """{"status_id":194,"added_energy":0.2,"config_data":{"group_id":1,"charger_id":2}}""";

        // Act
        await charger.PauseChargingAsync(CancellationToken.None);
        sessions.SetResult("""{"data":[{"attributes":{"energy":2000}}]}""");
        await poll;

        // Assert
        var years = DateTimeOffset.UtcNow.Year - 2019 + 1;
        Assert.Equal(years * 2000m + 200m, charger.TotalConsumedEnergy);
    }

    [Fact]
    public async Task WhenTheSerialNumberChanges_ThenTheValuesOfTheFormerChargerAreGoneBeforeTheNewOneIsVisible()
    {
        // Arrange
        var (charger, _) = TestCharger.Create(
            () => Task.FromResult("""{"status_id":182,"max_available_power":16,"config_data":{"group_id":1,"charger_id":2,"max_charging_current":6}}"""));
        await charger.PollAsync(CancellationToken.None);
        Assert.Equal((true, 6m), (charger.IsPaused, charger.ChargingCurrentLimit));
        var serialNumbers = new List<string>();
        charger.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName is nameof(WallboxCharger.LastUpdated) or nameof(WallboxCharger.IsPluggedIn))
            {
                serialNumbers.Add(charger.SerialNumber);
            }
        };

        // Act
        charger.SerialNumber = "670000";

        // Assert
        Assert.Equal([TestCharger.SerialNumber, TestCharger.SerialNumber], serialNumbers);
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
        Assert.Equal(10m, charger.ChargingCurrent);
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
        await poll;

        // Assert
        Assert.Equal((null, null), (charger.LastUpdated, charger.IsPluggedIn));
    }

    [Fact]
    public async Task WhenTheSerialNumberChangesBeforeTheSessionsAreRead_ThenTheyStayWithTheFormerCharger()
    {
        // Arrange: the sessions of the first poll belong to the former charger, the later ones to the new one.
        var years = DateTimeOffset.UtcNow.Year - 2019 + 1;
        var sessionReads = 0;
        var (charger, _) = TestCharger.Create(
            () => Task.FromResult("""{"status_id":194,"config_data":{"group_id":1,"charger_id":2}}"""),
            () => Task.FromResult(++sessionReads <= years ? """{"data":[{"attributes":{"energy":1000}}]}""" : """{"data":[{"attributes":{"energy":5000}}]}"""));
        var serialNumberSwitch = SerialNumberSwitch.Attach(charger, "670000", read: 2);

        // Act
        await charger.PollAsync(CancellationToken.None);
        if (!serialNumberSwitch.IsSwitched)
        {
            charger.SerialNumber = "670000";
        }

        await charger.PollAsync(CancellationToken.None);

        // Assert
        Assert.Equal(years * 5000m, charger.TotalConsumedEnergy);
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
        var sending = command switch
        {
            "pause" => charger.PauseChargingAsync(CancellationToken.None),
            "resume" => charger.ResumeChargingAsync(CancellationToken.None),
            "current" => charger.SetChargingCurrentLimitAsync(16, CancellationToken.None),
            "lock" => charger.LockAsync(CancellationToken.None),
            "price" => charger.SetEnergyPriceAsync(0.3m, CancellationToken.None),
            _ => charger.RebootAsync(CancellationToken.None)
        };

        // Act
        charger.SerialNumber = "670000";
        status.SetResult("""{"status_id":194}""");
        await poll;
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => sending);

        // Assert
        Assert.Contains("100001", exception.Message);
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
    public async Task WhenTheChargerHasNotAnsweredToItsSerialNumber_ThenTheCommandIsRefused(string command, bool hasFormerAnswered)
    {
        // Arrange: whoever sends the command can have decided it for the former charger a moment ago.
        Func<Task<string>> readStatus = () => Task.FromResult("""{"status_id":194}""");
        var (charger, handler) = hasFormerAnswered ? await TestCharger.CreateAnsweredAsync(readStatus) : TestCharger.Create(readStatus);
        charger.SerialNumber = "670000";
        Func<Task> send = command switch
        {
            "pause" => () => charger.PauseChargingAsync(CancellationToken.None),
            "resume" => () => charger.ResumeChargingAsync(CancellationToken.None),
            "current" => () => charger.SetChargingCurrentLimitAsync(16, CancellationToken.None),
            "lock" => () => charger.LockAsync(CancellationToken.None),
            _ => () => charger.RebootAsync(CancellationToken.None)
        };

        // Act
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(send);
        var requests = GetRequests(handler);
        await charger.PollAsync(CancellationToken.None);
        await send();

        // Assert
        Assert.Contains("670000 has not answered yet", exception.Message);
        Assert.Empty(requests);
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
        await sending;

        // Assert
        Assert.Contains("chargers/100001/remote-action", Assert.Single(handler.Requests, request => request.StartsWith("POST", StringComparison.Ordinal)));
    }

    // Without the sign in, only the methods of the requests.
    private static string[] GetRequests(StubHandler handler) =>
        [.. handler.Requests.Where(request => !request.Contains("signin")).Select(request => request.Split(' ')[0])];
}
