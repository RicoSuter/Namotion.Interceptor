using HomeBlaze.Samples.Tests.Testing;

namespace HomeBlaze.Samples.Tests;

/// <summary>
/// The car of a charger, which is at home from 11:30 to 17:00. It has 60 kWh, needs 30 kWh from the charger, of which 27 kWh reach its battery, and gets
/// 11.04 kW. The tests begin at 12:00.
/// </summary>
public class SimulatedCarTests
{
    [Fact]
    public async Task WhenTheCarReportsOften_ThenItTellsItsLevelOfNow()
    {
        // Arrange: 5.52 kWh until noon.
        await using var host = new HouseTestHost();
        var car = (await host.StartHouseAsync()).Chargers[HouseTestHost.DayCar].Car;
        var first = (car.BatteryLevel, car.IsPluggedIn, car.IsCharging, car.LastUpdated, car.ChargeLimit);

        // Act
        await host.AdvanceAsync(TimeSpan.FromHours(1));

        // Assert: 55 % at the arrival.
        Assert.Equal((0.633m, true, true, host.Now.AddHours(-1), 1m), first);
        Assert.Equal((0.798m, host.Now), (car.BatteryLevel, car.LastUpdated));
    }

    [Fact]
    public async Task WhenTheCarReportsRarely_ThenItTellsTheLevelAndThePlugOfItsLastReport()
    {
        // Arrange: at 12:00, 15:00 and 18:00.
        await using var host = new HouseTestHost();
        var house = host.CreateHouse();
        house.Chargers[HouseTestHost.DayCar].CarReportInterval = TimeSpan.FromHours(3);
        var car = (await host.StartHouseAsync(house)).Chargers[HouseTestHost.DayCar].Car;
        var noon = host.Now;

        // Act & Assert
        await host.AdvanceAsync(TimeSpan.FromMinutes(170));
        Assert.Equal((0.633m, true, noon), (car.BatteryLevel, car.IsPluggedIn, car.LastUpdated));

        // Full, and gone at 17:00.
        await host.AdvanceAsync(TimeSpan.FromMinutes(180));
        Assert.Equal((1m, true, false, noon.AddHours(3)), (car.BatteryLevel, car.IsPluggedIn, car.IsCharging, car.LastUpdated));

        // On the way it already has the level that it comes home with the next time.
        await host.AdvanceAsync(TimeSpan.FromMinutes(20));
        Assert.Equal((0.55m, false, noon.AddHours(6)), (car.BatteryLevel, car.IsPluggedIn, car.LastUpdated));
    }

    [Fact]
    public async Task WhenTheHouseLivesFaster_ThenTheTimeOfAReportIsTheOneOfTheClock()
    {
        // Arrange: an hour takes a minute. The car reports at 15:00 in the house.
        await using var host = new HouseTestHost();
        var house = host.CreateHouse();
        house.SpeedFactor = 60m;
        house.Chargers[HouseTestHost.DayCar].CarReportInterval = TimeSpan.FromHours(3);
        var car = (await host.StartHouseAsync(house)).Chargers[HouseTestHost.DayCar].Car;

        // Act
        await host.AdvanceAsync(TimeSpan.FromMinutes(4));

        // Assert
        Assert.Equal(host.Now.AddMinutes(-1), car.LastUpdated);
    }

    [Fact]
    public async Task WhenTheChargerIsOffline_ThenTheCarStillReports()
    {
        // Arrange
        await using var host = new HouseTestHost();
        var charger = (await host.StartHouseAsync()).Chargers[HouseTestHost.DayCar];

        // Act
        charger.TakeOffline();
        await host.AdvanceAsync(TimeSpan.FromHours(1));

        // Assert: the charger still shows the level from before.
        Assert.Equal((0.633m, 0.798m), (charger.ChargeLevel, charger.Car.BatteryLevel));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1441)]
    public async Task WhenTheIntervalIsNotSupported_ThenTheHouseSaysSo(int minutes)
    {
        // Arrange
        await using var host = new HouseTestHost();
        var house = host.CreateHouse();
        house.Chargers[HouseTestHost.DayCar].CarReportInterval = TimeSpan.FromMinutes(minutes);

        // Act
        await host.StartHouseAsync(house);

        // Assert
        Assert.StartsWith("Charger 'Day': CarReportInterval is ", house.StatusMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenTheCarHasAName_ThenItIsItsTitle()
    {
        // Act
        var charger = new SimulatedCharger { CarCapacity = 60m };

        // Assert
        Assert.Equal("Car", charger.Car.Title);
        charger.CarName = "Small car";
        Assert.Equal("Small car", charger.Car.Title);
    }
}
