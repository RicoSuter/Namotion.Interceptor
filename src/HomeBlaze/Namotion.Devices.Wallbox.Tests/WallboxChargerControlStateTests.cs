using HomeBlaze.Abstractions.Devices.Energy;
using Namotion.Devices.Wallbox.Model;
using Namotion.Devices.Wallbox.Tests.Testing;
using Xunit;

namespace Namotion.Devices.Wallbox.Tests;

/// <summary>
/// The states that a charger computes from the complete status: whether it is paused, follows commands and waits for power, which operations
/// are enabled and the color of its icon.
/// </summary>
public class WallboxChargerControlStateTests
{
    [Fact]
    public async Task WhenAPollFails_ThenWhetherTheChargerIsPausedAndFollowsCommandsIsUnknownAndNoOperationIsEnabled()
    {
        // Arrange
        var statusReads = 0;
        var (charger, _) = await TestCharger.CreateAnsweredAsync(() => Interlocked.Increment(ref statusReads) == 1
            ? Task.FromResult("""{"status_id":182,"config_data":{"locked":0}}""")
            : Task.FromException<string>(new HttpRequestException("No route to host.")));
        await charger.PollAsync(CancellationToken.None);
        var before = (charger.IsPaused, charger.ControlStatus, charger.Lock_IsEnabled, charger.ResumeCharging_IsEnabled);

        // Act: the failure keeps the last status.
        var exception = await Record.ExceptionAsync(() => charger.PollAsync(CancellationToken.None));

        // Assert
        Assert.IsType<HttpRequestException>(exception);
        Assert.Equal((true, VehicleChargerControlStatus.Available, true, true), before);
        Assert.Equal((WallboxChargerStatus.Paused, "Warning"), (charger.ChargerStatus, charger.IconColor));
        Assert.Equal((null, null, null), (charger.IsPaused, charger.ControlStatus, charger.IsWaitingForPower));
        Assert.Equal(
            (false, false, false, false),
            (charger.Lock_IsEnabled, charger.Unlock_IsEnabled, charger.PauseCharging_IsEnabled, charger.ResumeCharging_IsEnabled));
    }

    [Theory]
    [InlineData(0, null, null)]
    [InlineData(999, null, null)]
    [InlineData(14, null, VehicleChargerControlStatus.Error)]
    [InlineData(161, false, VehicleChargerControlStatus.Available)]
    [InlineData(164, false, VehicleChargerControlStatus.Available)]
    [InlineData(165, null, VehicleChargerControlStatus.Locked)]
    [InlineData(210, null, VehicleChargerControlStatus.Locked)]
    [InlineData(166, null, VehicleChargerControlStatus.Updating)]
    [InlineData(177, false, VehicleChargerControlStatus.SelfControlled)]
    [InlineData(182, true, VehicleChargerControlStatus.Available)]
    [InlineData(180, false, VehicleChargerControlStatus.Available)]
    [InlineData(183, false, VehicleChargerControlStatus.Available)]
    [InlineData(185, false, VehicleChargerControlStatus.Available)]
    [InlineData(187, false, VehicleChargerControlStatus.Error)]
    [InlineData(188, false, VehicleChargerControlStatus.Error)]
    [InlineData(189, false, VehicleChargerControlStatus.SelfControlled)]
    [InlineData(194, false, VehicleChargerControlStatus.Available)]
    public void WhenAStatusIsReported_ThenItTellsWhetherTheChargerFollowsCommands(int statusId, bool? isPaused, VehicleChargerControlStatus? expected)
    {
        // Arrange
        var charger = TestCharger.CreateWithoutCloud();

        // Act
        charger.ApplyStatus(new ChargerStatusResponse { StatusId = statusId });

        // Assert
        Assert.Equal((isPaused, expected), (charger.IsPaused, charger.ControlStatus));
    }

    [Theory]
    [InlineData(183, true)]
    [InlineData(184, true)]
    [InlineData(185, true)]
    [InlineData(186, true)]
    [InlineData(161, false)]
    [InlineData(165, false)]
    [InlineData(182, false)]
    [InlineData(189, false)]
    [InlineData(194, false)]
    [InlineData(14, false)]
    [InlineData(0, null)]
    [InlineData(999, null)]
    public void WhenAStatusIsReported_ThenTheVehicleWaitsForPowerOnlyInTheQueueOfPowerSharingOrPowerBoost(int statusId, bool? expected)
    {
        // Arrange
        var charger = TestCharger.CreateWithoutCloud();

        // Act
        charger.ApplyStatus(new ChargerStatusResponse { StatusId = statusId });

        // Assert
        Assert.Equal(expected, charger.IsWaitingForPower);
    }

    [Fact]
    public void WhenNoStatusIsApplied_ThenWhetherTheVehicleWaitsForPowerIsUnknown()
    {
        // Arrange
        var charger = TestCharger.CreateWithoutCloud();
        charger.ApplyStatus(new ChargerStatusResponse { StatusId = 183 });

        // Act
        charger.ApplyStatus(null);

        // Assert
        Assert.Null(charger.IsWaitingForPower);
    }

    [Theory]
    [InlineData(194, 0, true, VehicleChargerControlStatus.SelfControlled)]
    [InlineData(182, 0, true, VehicleChargerControlStatus.SelfControlled)]
    [InlineData(183, 0, true, VehicleChargerControlStatus.SelfControlled)]
    [InlineData(182, 1, false, VehicleChargerControlStatus.Locked)]
    [InlineData(194, 1, true, VehicleChargerControlStatus.Locked)]
    [InlineData(194, 0, false, VehicleChargerControlStatus.Available)]
    public void WhenEcoSmartOrTheLockIsOn_ThenTheChargerDoesNotFollowCommands(
        int statusId, int locked, bool isEcoSmartEnabled, VehicleChargerControlStatus expected)
    {
        // Arrange
        var charger = TestCharger.CreateWithoutCloud();

        // Act
        charger.ApplyStatus(new ChargerStatusResponse
        {
            StatusId = statusId,
            ConfigData = new ChargerConfiguration { Locked = locked, Ecosmart = new ChargerEcoSmart { IsEnabled = isEcoSmartEnabled } }
        });

        // Assert
        Assert.Equal(expected, charger.ControlStatus);
    }

    [Theory]
    [InlineData(0, true, VehicleChargerControlStatus.SelfControlled)]
    [InlineData(1, false, VehicleChargerControlStatus.Locked)]
    public void WhenTheFirstStatusHasEcoSmartOrTheLockOn_ThenTheControlStatusIsNeverAvailable(
        int locked, bool isEcoSmartEnabled, VehicleChargerControlStatus expected)
    {
        // Arrange
        var charger = TestCharger.CreateWithoutCloud();
        var changes = new List<VehicleChargerControlStatus?>();
        using var subscription = TestCharger.ObserveChanges(charger, change =>
        {
            if (change.Property.Name == nameof(WallboxCharger.ControlStatus))
            {
                changes.Add(change.GetNewValue<VehicleChargerControlStatus?>());
            }
        });

        // Act
        charger.ApplyStatus(new ChargerStatusResponse
        {
            StatusId = 194,
            ConfigData = new ChargerConfiguration { Locked = locked, Ecosmart = new ChargerEcoSmart { IsEnabled = isEcoSmartEnabled } }
        });

        // Assert
        Assert.Equal([expected], changes);
    }

    [Theory]
    [InlineData(194, "Success")]
    [InlineData(182, "Warning")]
    [InlineData(161, null)]
    [InlineData(0, null)]
    public void WhenAStatusIsReported_ThenTheIconShowsChargingOverPluggedIn(int statusId, string? expected)
    {
        // Arrange
        var charger = TestCharger.CreateWithoutCloud();

        // Act
        charger.ApplyStatus(new ChargerStatusResponse { StatusId = statusId });

        // Assert
        Assert.Equal(expected, charger.IconColor);
    }

    [Theory]
    [InlineData(161, 0, true, false, false, false)]
    [InlineData(161, 1, false, true, false, false)]
    [InlineData(194, 0, true, false, true, false)]
    [InlineData(182, 0, true, false, false, true)]
    [InlineData(0, 0, false, false, false, false)]
    public void WhenAStatusIsReported_ThenTheOperationsThatApplyAreEnabled(
        int statusId, int locked, bool isLockEnabled, bool isUnlockEnabled, bool isPauseEnabled, bool isResumeEnabled)
    {
        // Arrange
        var charger = TestCharger.CreateWithoutCloud();

        // Act
        charger.ApplyStatus(new ChargerStatusResponse { StatusId = statusId, ConfigData = new ChargerConfiguration { Locked = locked } });

        // Assert
        Assert.Equal(
            (isLockEnabled, isUnlockEnabled, isPauseEnabled, isResumeEnabled),
            (charger.Lock_IsEnabled, charger.Unlock_IsEnabled, charger.PauseCharging_IsEnabled, charger.ResumeCharging_IsEnabled));
    }

    [Fact]
    public void WhenNoStatusIsApplied_ThenNoOperationIsEnabled()
    {
        // Arrange
        var charger = TestCharger.CreateWithoutCloud();
        charger.ApplyStatus(new ChargerStatusResponse { StatusId = 182, ConfigData = new ChargerConfiguration { Locked = 1 } });

        // Act
        charger.ApplyStatus(null);

        // Assert
        Assert.Equal(
            (false, false, false, false, null),
            (charger.Lock_IsEnabled, charger.Unlock_IsEnabled, charger.PauseCharging_IsEnabled, charger.ResumeCharging_IsEnabled, charger.IconColor));
    }

    [Fact]
    public void WhenAStatusFollowsAnother_ThenEveryControlStateChangesOnlyToItsFormerOrItsNewValue()
    {
        // Arrange: every status with the lock and Eco-Smart off and on, and no status; without a value, both count as off.
        int[] statusIds = [0, 14, 161, 164, 165, 166, 177, 178, 180, 183, 185, 187, 188, 189, 194, 196, 210, 999];
        ChargerStatusResponse?[] statuses =
        [
            null,
            .. from statusId in statusIds
               from locked in new[] { 0, 1 }
               from isEcoSmartEnabled in new[] { false, true }
               select new ChargerStatusResponse
               {
                   StatusId = statusId,
                   ConfigData = new ChargerConfiguration { Locked = locked, Ecosmart = new ChargerEcoSmart { IsEnabled = isEcoSmartEnabled } }
               }
        ];
        var charger = TestCharger.CreateWithoutCloud();
        var changes = new List<(string Name, object? Value)>();
        using var subscription = TestCharger.ObserveChanges(charger, change =>
        {
            if (ReadControlStates(charger).ContainsKey(change.Property.Name))
            {
                changes.Add((change.Property.Name, change.GetNewValue<object?>()));
            }
        });
        var violations = new List<string>();

        // Act
        foreach (var former in statuses)
        {
            foreach (var next in statuses)
            {
                charger.ApplyStatus(former);
                var before = ReadControlStates(charger);
                changes.Clear();
                charger.ApplyStatus(next);
                var after = ReadControlStates(charger);
                violations.AddRange(changes
                    .Where(change => !Equals(change.Value, before[change.Name]) && !Equals(change.Value, after[change.Name]))
                    .Select(change => $"{change.Name} was {change.Value} from {Describe(former)} to {Describe(next)}"));
            }
        }

        // Assert
        Assert.Empty(violations);
    }

    private static Dictionary<string, object?> ReadControlStates(WallboxCharger charger) => new()
    {
        [nameof(WallboxCharger.ControlStatus)] = charger.ControlStatus,
        [nameof(WallboxCharger.IsPaused)] = charger.IsPaused,
        [nameof(WallboxCharger.IsWaitingForPower)] = charger.IsWaitingForPower,
        [nameof(WallboxCharger.IconColor)] = charger.IconColor,
        [nameof(WallboxCharger.Lock_IsEnabled)] = charger.Lock_IsEnabled,
        [nameof(WallboxCharger.Unlock_IsEnabled)] = charger.Unlock_IsEnabled,
        [nameof(WallboxCharger.PauseCharging_IsEnabled)] = charger.PauseCharging_IsEnabled,
        [nameof(WallboxCharger.ResumeCharging_IsEnabled)] = charger.ResumeCharging_IsEnabled
    };

    private static string Describe(ChargerStatusResponse? status) => status is null
        ? "no status"
        : $"{status.StatusId} (locked {status.ConfigData?.Locked}, Eco-Smart {status.ConfigData?.Ecosmart?.IsEnabled})";
}
