using HomeBlaze.Abstractions;
using HomeBlaze.Samples.Tests.Testing;

namespace HomeBlaze.Samples.Tests;

public class SimulatedHouseTests
{
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    [Fact]
    public async Task WhenTheHouseRuns_ThenItsMetersBalanceAtEveryUpdate()
    {
        // Arrange
        await using var host = new HouseTestHost();

        // Act
        var house = await host.StartHouseAsync();

        // Assert
        Assert.Equal((ServiceStatus.Running, null), (house.Status, house.StatusMessage));
        for (var update = 0; update < 60; update++)
        {
            await host.AdvanceAsync(Minute);
            Assert.Equal(
                house.HouseholdMeter.MeasuredPower + house.Chargers[HouseTestHost.DayCar].ChargingPower
                    - house.ProductionMeter.MeasuredPower - house.Battery.Power,
                house.GridMeter.MeasuredPower);
        }

        Assert.Equal(host.Now, house.HouseTime);
    }

    [Fact]
    public async Task WhenTheHouseStarts_ThenItHasLivedTheLastDays()
    {
        // Arrange
        await using var host = new HouseTestHost();

        // Act
        var house = await host.StartHouseAsync();

        // Assert: the car arrived half an hour ago and already got 5.52 kWh of its 30, of which 10 % are lost.
        var charger = house.Chargers[HouseTestHost.DayCar];
        Assert.Equal((true, true, 0.633m), (charger.IsPluggedIn, charger.IsCharging, charger.ChargeLevel));
    }

    [Fact]
    public async Task WhenHistoryIsStillOpening_ThenTheHouseWaitsForIt()
    {
        // Arrange
        await using var host = new HouseTestHost();
        var coverage = host.History.CoverageRanges;
        host.History.CoverageRanges = [];
        var house = await host.StartHouseAsync();
        Assert.Equal((ServiceStatus.Starting, null), (house.Status, house.GridMeter.MeasuredPower));

        // Act
        host.History.CoverageRanges = coverage;
        await host.AdvanceAsync(TimeSpan.FromMilliseconds(500));

        // Assert
        Assert.Equal(ServiceStatus.Running, house.Status);
        Assert.NotNull(house.GridMeter.MeasuredPower);
    }

    [Fact]
    public async Task WhenThereIsNoHistory_ThenTheHouseStartsWithoutIt()
    {
        // Arrange
        await using var host = new HouseTestHost();
        host.History.CoverageRanges = [];
        var house = await host.StartHouseAsync();

        // Act
        await host.AdvanceAsync(TimeSpan.FromSeconds(30));

        // Assert
        Assert.Equal(ServiceStatus.Running, house.Status);
    }

    [Fact]
    public async Task WhenTheSpeedFactorIs60_ThenAnHourPassesInAMinute()
    {
        // Arrange
        await using var host = new HouseTestHost();
        var house = host.CreateHouse();
        house.SpeedFactor = 60m;
        await host.StartHouseAsync(house);
        var start = house.HouseTime!.Value;

        // Act
        await host.AdvanceAsync(Minute);

        // Assert
        Assert.Equal(start.AddHours(1), house.HouseTime);
    }

    [Fact]
    public async Task WhenACloudStarts_ThenThePvDropsUntilItEnds()
    {
        // Arrange
        await using var host = new HouseTestHost();
        var house = await host.StartHouseAsync();
        var clear = house.ProductionMeter.MeasuredPower!.Value;

        // Act
        house.StartCloud();
        var cloudy = house.ProductionMeter.MeasuredPower.Value;
        house.EndCloud();

        // Assert
        Assert.Equal(clear * 0.2m, cloudy, 0);
        Assert.Equal(clear, house.ProductionMeter.MeasuredPower);
        Assert.False(house.IsCloudy);
    }

    [Fact]
    public async Task WhenAMeterIsOffline_ThenItsValuesAreUnknownUntilItIsBack()
    {
        // Arrange
        await using var host = new HouseTestHost();
        var house = await host.StartHouseAsync();
        var meter = house.GridMeter;
        var energy = meter.TotalImportedEnergy!.Value;

        // Act
        meter.TakeOffline();
        await host.AdvanceAsync(TimeSpan.FromHours(12));
        var offline = (meter.MeasuredPower, meter.TotalImportedEnergy, meter.TotalExportedEnergy, meter.IsOffline);
        meter.BringOnline();

        // Assert: its counter went on.
        Assert.Equal((null, null, null, true), offline);
        Assert.NotNull(meter.MeasuredPower);
        Assert.True(meter.TotalImportedEnergy > energy);
        Assert.NotNull(house.ProductionMeter.MeasuredPower);
    }

    [Theory]
    [InlineData(0, 10, 4, "SpeedFactor")]
    [InlineData(1, -1, 4, "BatteryCapacity")]
    [InlineData(1, 10, -1, "Persons")]
    public async Task WhenASettingIsInvalid_ThenTheStatusNamesIt(decimal speedFactor, decimal batteryCapacity, int persons, string setting)
    {
        // Arrange
        await using var host = new HouseTestHost();
        var house = host.CreateHouse();
        house.SpeedFactor = speedFactor;
        house.BatteryCapacity = batteryCapacity;
        house.Persons = persons;

        // Act
        await host.StartHouseAsync(house);

        // Assert
        Assert.Equal(ServiceStatus.Error, house.Status);
        Assert.Contains(setting, house.StatusMessage);
        Assert.Null(house.GridMeter.MeasuredPower);
    }

    [Fact]
    public async Task WhenTheHouseHasNoBattery_ThenTheBatteryHasNoValues()
    {
        // Arrange
        await using var host = new HouseTestHost();
        var house = host.CreateHouse();
        house.BatteryCapacity = 0m;

        // Act
        await host.StartHouseAsync(house);

        // Assert
        Assert.Equal((null, null), (house.Battery.BatteryLevel, house.Battery.Power));
        Assert.NotNull(house.GridMeter.MeasuredPower);
    }

    [Fact]
    public async Task WhenASavedConfigurationReplacesTheChargers_ThenTheCarStaysPluggedIn()
    {
        // Arrange
        await using var host = new HouseTestHost();
        var house = await host.StartHouseAsync();
        var before = house.Chargers[HouseTestHost.DayCar];
        await before.SetChargingCurrentLimitAsync(10, CancellationToken.None);
        var level = before.ChargeLevel;

        // Act
        house.Chargers = host.CreateHouse().Chargers;
        await house.ApplyConfigurationAsync(CancellationToken.None);

        // Assert
        var after = house.Chargers[HouseTestHost.DayCar];
        Assert.NotSame(before, after);
        Assert.Equal((true, 10m, level), (after.IsPluggedIn, after.ChargingCurrentLimit, after.ChargeLevel));
    }

    [Fact]
    public async Task WhenAChargerIsAdded_ThenItsCarIsThereAtOnce()
    {
        // Arrange
        await using var host = new HouseTestHost();
        var house = await host.StartHouseAsync();

        // Act
        var added = new SimulatedCharger { ArrivalTime = new TimeOnly(10, 0), DepartureTime = new TimeOnly(16, 0) };
        house.Chargers = new Dictionary<string, SimulatedCharger>(house.Chargers) { ["Added"] = added };
        await house.ApplyConfigurationAsync(CancellationToken.None);

        // Assert
        Assert.Equal((true, 11040m), (added.IsPluggedIn, added.ChargingPower));
    }

    [Fact]
    public async Task WhenTheHouseIsStopped_ThenAChangedConfigurationDoesNotStartIt()
    {
        // Arrange
        await using var host = new HouseTestHost();
        var house = await host.StartHouseAsync();
        await house.StopAsync(CancellationToken.None);

        // Act
        await house.ApplyConfigurationAsync(CancellationToken.None);
        house.StartCloud();

        // Assert
        Assert.Equal((ServiceStatus.Stopped, true), (house.Status, house.IsCloudy));
        Assert.Throws<InvalidOperationException>(house.Chargers[HouseTestHost.DayCar].Unplug);
    }
}
