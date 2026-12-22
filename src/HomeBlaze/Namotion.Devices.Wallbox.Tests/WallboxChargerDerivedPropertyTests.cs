using Namotion.Devices.Wallbox.Model;
using Namotion.Devices.Wallbox.Tests.Testing;
using Xunit;

namespace Namotion.Devices.Wallbox.Tests;

public class WallboxChargerDerivedPropertyTests
{
    private static WallboxCharger CreateCharger()
    {
        return TestCharger.CreateWithoutCloud();
    }

    // Title

    [Fact]
    public void WhenNameSet_ThenTitleIsName()
    {
        // Arrange
        var charger = CreateCharger();

        // Act
        charger.Name = "Garage Charger";

        // Assert
        Assert.Equal("Garage Charger", charger.Title);
    }

    [Fact]
    public void WhenNameEmpty_ThenTitleIsSerialNumber()
    {
        // Arrange
        var charger = CreateCharger();

        // Act
        charger.SerialNumber = "910037";

        // Assert
        Assert.Equal("910037", charger.Title);
    }

    // IconColor

    [Fact]
    public void WhenDisconnected_ThenIconColorNull()
    {
        // Arrange
        var charger = CreateCharger();
        charger.IsConnected = false;

        // Act & Assert
        Assert.Null(charger.IconColor);
    }

    [Fact]
    public void WhenConnectedAndCharging_ThenIconColorSuccess()
    {
        // Arrange
        var charger = CreateCharger();
        charger.IsConnected = true;
        charger.IsCharging = true;

        // Act & Assert
        Assert.Equal("Success", charger.IconColor);
    }

    [Fact]
    public void WhenConnectedAndPluggedIn_ThenIconColorWarning()
    {
        // Arrange
        var charger = CreateCharger();
        charger.IsConnected = true;
        charger.IsCharging = false;
        charger.IsPluggedIn = true;

        // Act & Assert
        Assert.Equal("Warning", charger.IconColor);
    }

    [Fact]
    public void WhenConnectedAndIdle_ThenIconColorDefault()
    {
        // Arrange
        var charger = CreateCharger();
        charger.IsConnected = true;
        charger.IsCharging = false;
        charger.IsPluggedIn = false;

        // Act & Assert
        Assert.Null(charger.IconColor);
    }

    // Operation enable conditions

    [Fact]
    public void WhenConnectedAndNotLocked_ThenLockEnabled()
    {
        // Arrange
        var charger = CreateCharger();
        charger.IsConnected = true;
        charger.IsLocked = false;

        // Act & Assert
        Assert.True(charger.Lock_IsEnabled);
        Assert.False(charger.Unlock_IsEnabled);
    }

    [Fact]
    public void WhenConnectedAndLocked_ThenUnlockEnabled()
    {
        // Arrange
        var charger = CreateCharger();
        charger.IsConnected = true;
        charger.IsLocked = true;

        // Act & Assert
        Assert.False(charger.Lock_IsEnabled);
        Assert.True(charger.Unlock_IsEnabled);
    }

    [Fact]
    public void WhenDisconnected_ThenNoOperationsEnabled()
    {
        // Arrange
        var charger = CreateCharger();
        charger.IsConnected = false;

        // Act & Assert
        Assert.False(charger.Lock_IsEnabled);
        Assert.False(charger.Unlock_IsEnabled);
        Assert.False(charger.PauseCharging_IsEnabled);
        Assert.False(charger.ResumeCharging_IsEnabled);
    }

    [Fact]
    public void WhenCharging_ThenPauseEnabled()
    {
        // Arrange
        var charger = CreateCharger();
        charger.IsConnected = true;
        charger.IsCharging = true;

        // Act & Assert
        Assert.True(charger.PauseCharging_IsEnabled);
    }

    [Fact]
    public void WhenPaused_ThenResumeEnabled()
    {
        // Arrange
        var charger = CreateCharger();
        charger.IsConnected = true;
        charger.ChargerStatus = WallboxChargerStatus.Paused;

        // Act & Assert
        Assert.True(charger.ResumeCharging_IsEnabled);
    }

    // Transitions

    [Fact]
    public void WhenAStatusFollowsAnother_ThenEveryDerivedStateChangesOnlyToItsFormerOrItsNewValue()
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
        var charger = CreateCharger();
        var changes = new List<(string Name, object? Value)>();
        using var subscription = TestCharger.ObserveChanges(charger, change =>
        {
            if (ReadDerivedStates(charger).ContainsKey(change.Property.Name))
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
                var before = ReadDerivedStates(charger);
                changes.Clear();
                charger.ApplyStatus(next);
                var after = ReadDerivedStates(charger);
                violations.AddRange(changes
                    .Where(change => !Equals(change.Value, before[change.Name]) && !Equals(change.Value, after[change.Name]))
                    .Select(change => $"{change.Name} was {change.Value} from {Describe(former)} to {Describe(next)}"));
            }
        }

        // Assert
        Assert.Empty(violations);
    }

    private static Dictionary<string, object?> ReadDerivedStates(WallboxCharger charger) => new()
    {
        [nameof(WallboxCharger.ControlStatus)] = charger.ControlStatus,
        [nameof(WallboxCharger.IsPaused)] = charger.IsPaused,
        [nameof(WallboxCharger.IconColor)] = charger.IconColor,
        [nameof(WallboxCharger.Lock_IsEnabled)] = charger.Lock_IsEnabled,
        [nameof(WallboxCharger.Unlock_IsEnabled)] = charger.Unlock_IsEnabled,
        [nameof(WallboxCharger.PauseCharging_IsEnabled)] = charger.PauseCharging_IsEnabled,
        [nameof(WallboxCharger.ResumeCharging_IsEnabled)] = charger.ResumeCharging_IsEnabled
    };

    private static string Describe(ChargerStatusResponse? status) => status is null
        ? "no status"
        : $"{status.StatusId} (locked {status.ConfigData?.Locked}, Eco-Smart {status.ConfigData?.Ecosmart?.IsEnabled})";

    // Manufacturer is always "Wallbox"

    [Fact]
    public void WhenCreated_ThenManufacturerIsWallbox()
    {
        // Arrange & Act
        var charger = CreateCharger();

        // Assert
        Assert.Equal("Wallbox", charger.Manufacturer);
    }

    // IPowerSensor delegation

    [Fact]
    public void WhenChargingPowerSet_ThenPowerDelegates()
    {
        // Arrange
        var charger = CreateCharger();

        // Act
        charger.ChargingPower = 7360m;

        // Assert
        Assert.Equal(7360m, charger.Power);
    }
}
