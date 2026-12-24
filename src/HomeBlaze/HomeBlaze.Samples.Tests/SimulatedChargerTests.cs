using HomeBlaze.Abstractions.Devices.Energy;
using HomeBlaze.Samples.Tests.Testing;

namespace HomeBlaze.Samples.Tests;

public class SimulatedChargerTests
{
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    [Fact]
    public async Task WhenTheMaximumCurrentChanges_ThenTheCarFollowsIt()
    {
        // Arrange
        await using var host = new HouseTestHost();
        var charger = (await host.StartHouseAsync()).Chargers[HouseTestHost.DayCar];
        Assert.Equal((11040m, 16m, 16m, 11040m, 3), (
            charger.ChargingPower, charger.ChargingCurrentLimit, charger.MaximumChargingCurrentLimit, charger.MaximumChargingPower, charger.ChargingPhases));

        // Act
        await charger.SetChargingCurrentLimitAsync(6, CancellationToken.None);

        // Assert
        Assert.Equal((4140m, 6m, true), (charger.ChargingPower, charger.ChargingCurrentLimit, charger.IsCharging));
    }

    [Theory]
    [InlineData(5)]
    [InlineData(17)]
    public async Task WhenTheCurrentIsNotSupported_ThenItThrows(int amperes)
    {
        // Arrange
        await using var host = new HouseTestHost();
        var charger = (await host.StartHouseAsync()).Chargers[HouseTestHost.DayCar];

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => charger.SetChargingCurrentLimitAsync(amperes, CancellationToken.None));
        Assert.Equal(16m, charger.ChargingCurrentLimit);
    }

    [Fact]
    public async Task WhenChargingIsPaused_ThenTheCarDrawsNothingUntilItIsResumed()
    {
        // Arrange
        await using var host = new HouseTestHost();
        var charger = (await host.StartHouseAsync()).Chargers[HouseTestHost.DayCar];

        // Act
        await charger.PauseChargingAsync(CancellationToken.None);
        var level = charger.ChargeLevel;
        await host.AdvanceAsync(Minute);

        // Assert
        Assert.Equal((0m, false, true, true), (charger.ChargingPower, charger.IsCharging, charger.IsPluggedIn, charger.IsPaused));
        Assert.Equal(level, charger.ChargeLevel);
        Assert.Equal((false, true), (charger.PauseCharging_IsEnabled, charger.ResumeCharging_IsEnabled));

        // Act
        await charger.ResumeChargingAsync(CancellationToken.None);

        // Assert
        Assert.Equal((11040m, true, false), (charger.ChargingPower, charger.IsCharging, charger.IsPaused));
    }

    [Fact]
    public async Task WhenACarIsPluggedInByHand_ThenItChargesWhatItWantsAndStaysPluggedIn()
    {
        // Arrange: 5520 Wh are half an hour with 16 A.
        await using var host = new HouseTestHost();
        var charger = (await host.StartHouseAsync()).Chargers[HouseTestHost.DayCar];
        charger.Unplug();
        Assert.Equal((false, false, null, null), (charger.IsPluggedIn, charger.IsCharging, charger.ChargeLevel, charger.ChargingPhases));
        var energy = charger.TotalConsumedEnergy!.Value;

        // Act
        charger.PlugIn(5.52m);
        await host.AdvanceAsync(29 * Minute);
        var charging = (charger.IsCharging, charger.IsPluggedIn);
        await host.AdvanceAsync(Minute);

        // Assert
        Assert.Equal((true, true), charging);
        Assert.Equal((false, true, 0m, 1m), (charger.IsCharging, charger.IsPluggedIn, charger.ChargingPower, charger.ChargeLevel));
        Assert.Equal(energy + 5520m, charger.TotalConsumedEnergy);
    }

    [Fact]
    public async Task WhenACommandDoesNotFitTheState_ThenItThrows()
    {
        // Arrange
        await using var host = new HouseTestHost();
        var house = host.CreateHouse();
        var charger = house.Chargers[HouseTestHost.DayCar];
        var beforeTheStart = await Assert.ThrowsAsync<InvalidOperationException>(() => charger.PauseChargingAsync(CancellationToken.None));
        await host.StartHouseAsync(house);

        // Act & Assert
        Assert.Contains("not running", beforeTheStart.Message);
        Assert.Throws<InvalidOperationException>(() => charger.PlugIn(10m));
        charger.Unplug();
        Assert.Throws<InvalidOperationException>(charger.Unplug);
        Assert.Throws<ArgumentOutOfRangeException>(() => charger.PlugIn(0m));
        Assert.Throws<ArgumentOutOfRangeException>(() => charger.PlugIn(61m));
        await Assert.ThrowsAsync<InvalidOperationException>(() => charger.PauseChargingAsync(CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => charger.ResumeChargingAsync(CancellationToken.None));
    }

    [Fact]
    public async Task WhenTheChargerIsOffline_ThenItKeepsItsLastValuesUntilItIsBack()
    {
        // Arrange
        await using var host = new HouseTestHost();
        var charger = (await host.StartHouseAsync()).Chargers[HouseTestHost.DayCar];
        var energy = charger.TotalConsumedEnergy!.Value;
        var updated = charger.LastUpdated;

        // Act
        charger.TakeOffline();
        await host.AdvanceAsync(30 * Minute);

        // Assert: as a real one that cannot be asked. Only its connection says that nothing of it is from now.
        Assert.Equal((true, false, updated), (charger.IsOffline, charger.IsConnected, charger.LastUpdated));
        Assert.Equal((true, true, false, 11040m, energy), (charger.IsPluggedIn, charger.IsCharging, charger.IsPaused, charger.ChargingPower, charger.TotalConsumedEnergy));
        Assert.Equal((false, true, false), (charger.TakeOffline_IsEnabled, charger.BringOnline_IsEnabled, charger.PauseCharging_IsEnabled));

        // Act
        charger.BringOnline();

        // Assert: its car went on charging.
        Assert.Equal((false, true, true, 11040m), (charger.IsOffline, charger.IsConnected, charger.IsPluggedIn, charger.ChargingPower));
        Assert.Equal(energy + 5520m, charger.TotalConsumedEnergy);
    }

    [Fact]
    public async Task WhenTheChargerIsOffline_ThenItsCommandsFail()
    {
        // Arrange
        await using var host = new HouseTestHost();
        var charger = (await host.StartHouseAsync()).Chargers[HouseTestHost.DayCar];
        charger.TakeOffline();

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() => charger.PauseChargingAsync(CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => charger.ResumeChargingAsync(CancellationToken.None));
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => charger.SetChargingCurrentLimitAsync(10, CancellationToken.None));
        Assert.Contains("offline", exception.Message);
        charger.BringOnline();
        Assert.Equal((16m, false), (charger.ChargingCurrentLimit, charger.IsPaused));
    }

    [Fact]
    public async Task WhenASavedConfigurationReplacesAnOfflineCharger_ThenItStaysOffline()
    {
        // Arrange
        await using var host = new HouseTestHost();
        var house = await host.StartHouseAsync();
        house.Chargers[HouseTestHost.DayCar].TakeOffline();

        // Act
        house.Chargers = host.CreateHouse().Chargers;
        await house.ApplyConfigurationAsync(CancellationToken.None);

        // Assert
        Assert.Equal((true, null), (house.Chargers[HouseTestHost.DayCar].IsOffline, house.Chargers[HouseTestHost.DayCar].IsPluggedIn));
    }

    [Fact]
    public async Task WhenTwoChargersShareACable_ThenTheSecondCarTakesHalfOfIt()
    {
        // Arrange
        await using var host = new HouseTestHost();
        var house = host.CreateHouse();
        house.SharedCableCurrent = 16m;
        house.Chargers = new Dictionary<string, SimulatedCharger>(house.Chargers) { ["Evening"] = new() { ArrivalTime = new TimeOnly(18, 0) } };
        await host.StartHouseAsync(house);
        var (first, second) = (house.Chargers[HouseTestHost.DayCar], house.Chargers["Evening"]);
        Assert.Equal((11040m, 0m), (first.ChargingPower, second.ChargingPower));

        // Act
        second.PlugIn(20m);

        // Assert
        Assert.Equal((5520m, 5520m), (first.ChargingPower, second.ChargingPower));
        Assert.Equal((16m, 16m), (first.ChargingCurrentLimit, second.ChargingCurrentLimit));
    }

    [Fact]
    public async Task WhenTheCableHasNoPowerLeft_ThenTheSecondCarWaitsForIt()
    {
        // Arrange: 11 A are too little for twice the lowest current.
        await using var host = new HouseTestHost();
        var house = host.CreateHouse();
        house.SharedCableCurrent = 11m;
        house.Chargers = new Dictionary<string, SimulatedCharger>(house.Chargers) { ["Evening"] = new() { ArrivalTime = new TimeOnly(18, 0) } };
        await host.StartHouseAsync(house);
        var (first, second) = (house.Chargers[HouseTestHost.DayCar], house.Chargers["Evening"]);

        // Act
        second.PlugIn(20m);

        // Assert
        Assert.Equal((false, true), (first.IsWaitingForPower, second.IsWaitingForPower));
    }
}
