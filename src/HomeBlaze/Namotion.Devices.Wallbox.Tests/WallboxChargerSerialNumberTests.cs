using HomeBlaze.Abstractions;
using Namotion.Devices.Wallbox.Model;
using Namotion.Devices.Wallbox.Tests.Testing;
using Namotion.Interceptor.Testing;
using Xunit;

namespace Namotion.Devices.Wallbox.Tests;

/// <summary>
/// A change of the serial number: free before the first request, and after it the charger is retired for good, so that it shows no value of
/// the former charger and sends no request anymore.
/// </summary>
public class WallboxChargerSerialNumberTests
{
    private const string NewSerialNumber = "670000";

    [Theory]
    [InlineData("pause")]
    [InlineData("current")]
    [InlineData("reboot")]
    public async Task WhenTheSerialNumberChangesBeforeTheFirstRequest_ThenTheChargerWorksWithTheNewNumber(string command)
    {
        // Arrange: the number is set after the constructor, as a configuration or a setup sets it.
        var (charger, handler) = TestCharger.Create(() => Task.FromResult("""{"status_id":194}"""));

        // Act
        charger.SerialNumber = NewSerialNumber;
        var refusal = await Record.ExceptionAsync(() => TestCharger.SendAsync(charger, command, CancellationToken.None));
        var requestsOfRefusal = GetRequests(handler);
        await charger.PollAsync(CancellationToken.None);
        await TestCharger.SendAsync(charger, command, CancellationToken.None);

        // Assert: a command is sent only to a charger that has answered.
        Assert.Contains($"{NewSerialNumber} has not answered yet", Assert.IsType<InvalidOperationException>(refusal).Message);
        Assert.Empty(requestsOfRefusal);
        Assert.Equal(3, GetRequests(handler).Length);
        Assert.All(TestCharger.GetRequestsWithoutSignIn(handler), request => Assert.Contains($"/{NewSerialNumber}", request));
        Assert.Equal((true, ServiceStatus.Stopped, null), (charger.IsConnected, charger.Status, charger.StatusMessage));
    }

    [Fact]
    public async Task WhenTheSerialNumberChangesAfterTheFirstRequest_ThenTheValuesAreClearedWithoutAnOfflineState()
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
        charger.SerialNumber = NewSerialNumber;

        // Assert
        Assert.Equal((true, 6m, 10m), before);
        Assert.Equal(
            (null, false, null, null, null, null),
            (charger.LastUpdated, charger.IsConnected, charger.IsPluggedIn, charger.IsPaused, charger.ChargingCurrentLimit, charger.TotalConsumedEnergy));
        Assert.Equal((WallboxChargerStatus.Unknown, null), (charger.ChargerStatus, charger.ChargingCurrent));
        Assert.Equal((ServiceStatus.Stopped, WallboxCharger.RetiredMessage), (charger.Status, charger.StatusMessage));
        Assert.Contains((nameof(WallboxCharger.ChargerStatus), (object?)WallboxChargerStatus.Unknown), changes);
        Assert.DoesNotContain((nameof(WallboxCharger.ChargerStatus), (object?)WallboxChargerStatus.Disconnected), changes);
        Assert.DoesNotContain((nameof(WallboxCharger.StatusMessage), (object?)"Charger is offline"), changes);
        Assert.DoesNotContain((nameof(WallboxCharger.ChargingCurrent), (object?)0m), changes);
    }

    [Theory]
    [InlineData("pause")]
    [InlineData("resume")]
    [InlineData("current")]
    [InlineData("lock")]
    [InlineData("unlock")]
    [InlineData("price")]
    [InlineData("icp")]
    [InlineData("ecosmart")]
    [InlineData("reboot")]
    [InlineData("firmware")]
    [InlineData("toggle-port")]
    [InlineData("unlock-port")]
    public async Task WhenTheSerialNumberChangesAfterTheFirstRequest_ThenEveryOperationIsRefusedAndNothingIsSent(string operation)
    {
        // Arrange: lock-port is left out, because it sends nothing anyway while the charger is not known to be paused.
        var (charger, handler) = await TestCharger.CreateAnsweredAsync(() => Task.FromResult("""{"status_id":194}"""));
        charger.SerialNumber = NewSerialNumber;

        // Act
        var refusal = await Record.ExceptionAsync(() => TestCharger.SendAsync(charger, operation, CancellationToken.None));
        await charger.PollAsync(CancellationToken.None);

        // Assert
        Assert.Equal(WallboxCharger.RetiredMessage, Assert.IsType<InvalidOperationException>(refusal).Message);
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData("pause", false)]
    [InlineData("resume", false)]
    [InlineData("current", false)]
    [InlineData("lock", false)]
    [InlineData("price", false)]
    [InlineData("reboot", false)]
    [InlineData("pause", true)]
    public async Task WhenTheSerialNumberChangesWhileACommandWaitsForTheRequestLock_ThenTheCommandIsRefusedAndSendsNothing(string command, bool isChangedBack)
    {
        // Arrange
        var status = new PendingAnswer();
        var (charger, handler) = await TestCharger.CreateAnsweredAsync(status.RequestAsync);
        var poll = charger.PollAsync(CancellationToken.None);
        await status.Requested.WaitAsync(TestTimeouts.Default);
        var sending = TestCharger.SendAsync(charger, command, CancellationToken.None);

        // Act: a change back to the former number does not undo the retirement.
        charger.SerialNumber = NewSerialNumber;
        if (isChangedBack)
        {
            charger.SerialNumber = TestCharger.SerialNumber;
        }

        status.Set("""{"status_id":194}""");
        await poll.WaitAsync(TestTimeouts.Default);
        var exception = await Record.ExceptionAsync(() => sending.WaitAsync(TestTimeouts.Default));

        // Assert
        Assert.Equal(WallboxCharger.RetiredMessage, Assert.IsType<InvalidOperationException>(exception).Message);
        Assert.Equal(["GET"], GetRequests(handler));
        Assert.Equal((null, null), (charger.LastUpdated, charger.IsPluggedIn));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenTheSerialNumberChangesWhileAStatusIsRead_ThenThatStatusIsNotApplied(bool isChangedBack)
    {
        // Arrange
        var status = new PendingAnswer();
        var (charger, _) = await TestCharger.CreateAnsweredAsync(status.RequestAsync);
        var poll = charger.PollAsync(CancellationToken.None);
        await status.Requested.WaitAsync(TestTimeouts.Default);

        // Act
        charger.SerialNumber = NewSerialNumber;
        if (isChangedBack)
        {
            charger.SerialNumber = TestCharger.SerialNumber;
        }

        var afterChange = (charger.LastUpdated, charger.IsConnected, charger.IsPluggedIn);
        status.Set("""{"status_id":194}""");
        await poll.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal((null, false, null), afterChange);
        Assert.Equal((null, false, null), (charger.LastUpdated, charger.IsConnected, charger.IsPluggedIn));
        Assert.Equal((ServiceStatus.Stopped, WallboxCharger.RetiredMessage), (charger.Status, charger.StatusMessage));
    }

    [Fact]
    public async Task WhenTheSerialNumberChangesWhileTheSessionsAreRead_ThenTheirEnergyIsNotAppliedAndNoStatusIsReadAnymore()
    {
        // Arrange
        var sessions = new PendingAnswer();
        var (charger, handler) = TestCharger.Create(
            () => Task.FromResult("""{"status_id":194,"config_data":{"group_id":1,"charger_id":2}}"""),
            sessions.RequestAsync);
        var poll = charger.PollAsync(CancellationToken.None);
        await sessions.Requested.WaitAsync(TestTimeouts.Default);

        // Act
        charger.SerialNumber = NewSerialNumber;
        sessions.Set("""{"data":[{"attributes":{"energy":1000}}]}""");
        await poll.WaitAsync(TestTimeouts.Default);
        await charger.PollAsync(CancellationToken.None);

        // Assert
        Assert.Null(charger.TotalConsumedEnergy);
        Assert.Single(handler.Requests, request => request.Contains("/chargers/status/", StringComparison.Ordinal));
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
                charger.SerialNumber = NewSerialNumber;
            }
        };

        // Act: the observer runs on the thread that writes the total of the sessions.
        await TestCharger.PollOnDedicatedThreadAsync(charger);

        // Assert
        Assert.NotNull(totalAtChange);
        Assert.Equal(NewSerialNumber, charger.SerialNumber);
        Assert.Equal((null, null), (charger.TotalConsumedEnergy, charger.LastUpdated));
    }

    [Fact]
    public async Task WhenTheSerialNumberChangesWhileACommandIsSent_ThenItReachesTheFormerChargerAndNoStatusIsReadAfterIt()
    {
        // Arrange
        var answer = new PendingAnswer();
        var (charger, handler) = await TestCharger.CreateAnsweredAsync(() => Task.FromResult("""{"status_id":194}"""), sendCommand: answer.RequestAsync);
        var sending = charger.ResumeChargingAsync(CancellationToken.None);
        await answer.Requested.WaitAsync(TestTimeouts.Default);

        // Act
        charger.SerialNumber = NewSerialNumber;
        answer.Set("{}");
        await sending.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Contains($"chargers/{TestCharger.SerialNumber}/remote-action", Assert.Single(TestCharger.GetRequestsWithoutSignIn(handler)));
        Assert.Equal((null, null), (charger.LastUpdated, charger.IsPluggedIn));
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

        // Act: the observer runs after the number is stored and before the change hook.
        charger.SerialNumber = NewSerialNumber;

        // Assert
        Assert.Equal(WallboxCharger.RetiredMessage, Assert.IsType<InvalidOperationException>(exception).Message);
        Assert.Empty(handler.Requests);
        await AsyncTestHelpers.WaitUntilAsync(() => charger.LastUpdated is null);
    }

    [Fact]
    public async Task WhenTheSerialNumberChangesWhileAStatusIsApplied_ThenACommandIsRefusedBeforeTheValuesAreCleared()
    {
        // Arrange: the observer runs in the drain that applies the status, so the clearing stays queued while it runs.
        var (charger, handler) = await TestCharger.CreateAnsweredAsync(() => Task.FromResult("""{"status_id":194}"""));
        Exception? exception = null;
        DateTimeOffset? lastUpdatedAtRefusal = null;
        TestCharger.RunOnFirstChange(charger, nameof(WallboxCharger.LastUpdated), () =>
        {
            charger.SerialNumber = NewSerialNumber;
            exception = Record.Exception(() => charger.PauseChargingAsync(CancellationToken.None).GetAwaiter().GetResult());
            lastUpdatedAtRefusal = charger.LastUpdated;
        });

        // Act
        await TestCharger.PollOnDedicatedThreadAsync(charger);

        // Assert
        Assert.NotNull(lastUpdatedAtRefusal);
        Assert.Equal(WallboxCharger.RetiredMessage, Assert.IsType<InvalidOperationException>(exception).Message);
        Assert.DoesNotContain(handler.Requests, request => request.StartsWith("POST", StringComparison.Ordinal));
        Assert.Null(charger.LastUpdated);
    }

    [Fact]
    public async Task WhenTheSameSerialNumberIsSet_ThenTheValuesStayAndTheChargerTakesCommands()
    {
        // Arrange
        var (charger, handler) = await TestCharger.CreateAnsweredAsync(() => Task.FromResult("""{"status_id":194}"""));
        var before = (charger.LastUpdated, charger.IsConnected, charger.IsPluggedIn, charger.ChargerStatus);
        var changes = new List<string?>();
        charger.PropertyChanged += (_, change) => changes.Add(change.PropertyName);

        // Act
        charger.SerialNumber = TestCharger.SerialNumber;
        var changesOfTheNumber = changes.ToArray();
        await charger.PauseChargingAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.NotNull(before.LastUpdated);
        Assert.Equal((true, true, WallboxChargerStatus.Charging), (before.IsConnected, before.IsPluggedIn, before.ChargerStatus));
        Assert.Empty(changesOfTheNumber);
        Assert.Equal(["POST", "GET"], GetRequests(handler));
    }

    [Fact]
    public async Task WhenTheWriteOfTheSerialNumberIsRejected_ThenTheChargerKeepsWorking()
    {
        // Arrange
        var (charger, handler) = await TestCharger.CreateAnsweredAsync(() => Task.FromResult("""{"status_id":194}"""));
        FailingPropertyWrite.Attach(charger, nameof(WallboxCharger.SerialNumber), failsAfterStore: false);

        // Act
        var writeException = Record.Exception(() => charger.SerialNumber = NewSerialNumber);
        await charger.PauseChargingAsync(CancellationToken.None);

        // Assert
        Assert.IsType<InvalidOperationException>(writeException);
        Assert.Equal(TestCharger.SerialNumber, charger.SerialNumber);
        Assert.Equal(["POST", "GET"], GetRequests(handler));
        Assert.All(TestCharger.GetRequestsWithoutSignIn(handler), request => Assert.Contains($"/{TestCharger.SerialNumber}", request));
    }

    [Fact]
    public async Task WhenTheWriteOfTheSerialNumberFailsAfterTheStore_ThenTheNextRequestRetiresTheCharger()
    {
        // Arrange
        var (charger, handler) = await TestCharger.CreateAnsweredAsync(() => Task.FromResult("""{"status_id":194}"""));
        FailingPropertyWrite.Attach(charger, nameof(WallboxCharger.SerialNumber), failsAfterStore: true);

        // Act: the change hook does not run, so the poll finds the new number.
        var writeException = Record.Exception(() => charger.SerialNumber = NewSerialNumber);
        await charger.PollAsync(CancellationToken.None);
        var refusal = await Record.ExceptionAsync(() => charger.PauseChargingAsync(CancellationToken.None));

        // Assert
        Assert.IsType<InvalidOperationException>(writeException);
        Assert.Equal(WallboxCharger.RetiredMessage, Assert.IsType<InvalidOperationException>(refusal).Message);
        Assert.Empty(handler.Requests);
        Assert.Equal((null, ServiceStatus.Stopped, WallboxCharger.RetiredMessage), (charger.LastUpdated, charger.Status, charger.StatusMessage));
    }

    // Without the sign in, only the methods of the requests.
    private static string[] GetRequests(StubHandler handler) =>
        [.. TestCharger.GetRequestsWithoutSignIn(handler).Select(request => request.Split(' ')[0])];
}
