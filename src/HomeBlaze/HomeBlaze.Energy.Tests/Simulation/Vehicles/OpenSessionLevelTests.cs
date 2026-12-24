using HomeBlaze.Energy.Tests.Testing;

namespace HomeBlaze.Energy.Tests.Simulation.Vehicles;

/// <summary>
/// What a car with a known level wants while it is still plugged in. Without one it wants 10 kWh. 10 points of its 60 kWh are 6666.7 Wh from the charger.
/// </summary>
public class OpenSessionLevelTests
{
    [Theory]
    [InlineData(0.2, 0.8, 40_000)]
    [InlineData(0.2, null, 10_000)] // more than the 6666.7 Wh up to the minimum level
    [InlineData(0.0, null, 20_000)]
    [InlineData(0.9, 0.8, 0)]
    [InlineData(null, 0.8, 10_000)]
    public void WhenTheCarIsStillPluggedIn_ThenItWantsWhatIsMissing(double? level, double? chargeLimit, int expectedEnergy)
    {
        // Arrange
        var house = new ConstructedHouse(30).AddSession(1, 20, null, 0m, 0m).AddVehicle(1, "Car");
        if (level is { } known)
        {
            house.ReportLevel("Car", 18, (decimal)known, (decimal?)chargeLimit);
        }

        // Act
        var session = house.Run().Results.Sessions.Single();

        // Assert
        Assert.Equal(expectedEnergy, session.WithoutManager.Energy.Total + session.WithoutManager.MissingEnergy, 6);
        Assert.Equal(expectedEnergy, session.WithManager.Energy.Total + session.WithManager.MissingEnergy, 6);
    }

    [Theory]
    [InlineData(0.8, 40_000, true)]
    [InlineData(0.25, 1_840, false)] // 22.8 % is full for this limit
    [InlineData(null, 10_000, true)] // no car stops by itself with less than half
    public void WhenTheCarPausesClearlyBelowItsLimit_ThenItIsNotFull(double? chargeLimit, int expectedEnergy, bool isBelowLimit)
    {
        // Arrange: it charges for 10 min and then pauses for an hour.
        var house = new ConstructedHouse(21).SetPv(10, 16, 8000).SetChargingPower(1, 20, 20 + 1 / 6d, 11040).AddSession(1, 20, null, 1_840m)
            .ChangeSession(session => session with { ChargingStartedAt = session.PluggedInAt, ChargingEndedAt = session.PluggedInAt.AddMinutes(10) })
            .AddVehicle(1, "Car").ReportLevel("Car", 18, 0.2m, (decimal?)chargeLimit);

        // Act
        var session = house.Run().Results.Sessions.Single();

        // Assert
        Assert.Equal(expectedEnergy, session.WithManager.Energy.Total + session.WithManager.MissingEnergy, 6);
        Assert.Equal(isBelowLimit, session.Vehicle!.IsReallyBelowLimit);
    }

    [Theory]
    [InlineData(0.79, 0, false)]
    [InlineData(0.5, 0, true)]
    [InlineData(0.5, 18_000, false)] // 27 points more since the reading
    public void WhenTheCarHasReportedSinceThePlugIn_ThenItsLastReadingSaysWhetherItIsFull(double lastLevel, int energySince, bool isBelowLimit)
    {
        // Arrange: 20 % at the plug in and a limit of 80 %. By its energy alone, the car would only have 63.2 %.
        var house = new ConstructedHouse(24).SetChargingPower(1, 20, 22, 11040).AddSession(1, 20, null, 22_080m)
            .ChangeSession(session => session with { ChargingStartedAt = session.PluggedInAt, ChargingEndedAt = session.PluggedInAt.AddHours(2) })
            .AddVehicle(1, "Car").ReportLevel("Car", 18, 0.2m, chargeLimit: 0.8m).ReportLevel("Car", 20, 0.2m).ReportLevel("Car", 22, (decimal)lastLevel)
            .ChangeSession(session => session with { Readings = session.Readings! with { Energy = 22_080m, EnergySinceLastReading = energySince } });

        // Act
        var session = house.Run().Results.Sessions.Single();

        // Assert
        Assert.Equal(isBelowLimit, session.Vehicle!.IsReallyBelowLimit);
        Assert.Equal(isBelowLimit ? 40_000m : 22_080m, session.WithoutManager.Energy.Total + session.WithoutManager.MissingEnergy, 6);
    }

    [Fact]
    public void WhenTheCarAlreadyGotMore_ThenItWantsWhatItGot()
    {
        // Arrange: 22.08 kWh, but only 10 points were missing.
        var house = new ConstructedHouse(22).SetChargingPower(1, 20, 22, 11040).AddSession(1, 20, null, 22_080m)
            .AddVehicle(1, "Car").ReportLevel("Car", 18, 0.7m, chargeLimit: 0.8m);

        // Act
        var session = house.Run().Results.Sessions.Single();

        // Assert
        Assert.Equal(22_080m, session.WithoutManager.Energy.Total, 6);
        Assert.Equal(0.8m, session.WithoutManager.Level);
    }
}
