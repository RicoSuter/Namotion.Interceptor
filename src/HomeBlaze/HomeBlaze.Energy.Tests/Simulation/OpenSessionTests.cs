using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Results;
using HomeBlaze.Energy.Tests.Testing;

namespace HomeBlaze.Energy.Tests.Simulation;

/// <summary>
/// Cars that are still plugged in at the end. What they want is not known yet, so it is assumed from their earlier sessions.
/// </summary>
public class OpenSessionTests
{
    [Fact]
    public void WhenTheCarHasNotChargedYetAndThereIsNoEarlierSession_ThenItWantsTenKilowattHours()
    {
        // Arrange: 8 kW of sun from 10:00 to 11:00, which is now.
        var house = new ConstructedHouse(11).SetPv(10, 11, 8000).AddSession(1, 8, null, 0m, 0m);

        // Act
        var update = house.Run();

        // Assert: without manager it charges at once with the 11.04 kW of the charger. With manager it gets 11 A from 10:05:30 on, which are
        // 7590 W for 54.5 min or 6894.25 Wh.
        var session = update.Results.Sessions.Single();
        Assert.Equal((10000m, 0m), (decimal.Round(session.WithoutManager.Energy.Total, 6), session.WithoutManager.MissingEnergy));
        Assert.Equal(house.At(8) + TimeSpan.FromMinutes(54.5), session.WithoutManager.EndedAt);
        Assert.Equal((6894.25m, 3105.75m), (decimal.Round(session.WithManager.Energy.Total, 6), decimal.Round(session.WithManager.MissingEnergy, 6)));
        Assert.Equal((7590m, LoadReasonKind.OnSurplus), (update.Loads.Single().Power, update.Loads.Single().Reason.Kind));
        Assert.Equal(0m, session.Real.Energy.Total);
    }

    [Fact]
    public void WhenThereAreEarlierSessions_ThenTheCarWantsTheirAverageWithTheirAveragePower()
    {
        // Arrange: 6 and 9 kWh at this charger. The session without charging and the one of the other charger say nothing about it.
        var house = new ConstructedHouse(40, chargerCount: 2)
            .AddCar(1, 1, 5, 6000m, 4000m).AddCar(1, 6, 10, 9000m, 6000m).AddSession(1, 11, 12, 0m, 0m).AddCar(2, 1, 8, 33120m)
            .AddSession(1, 30, null, 0m, 0m);

        // Act
        var session = house.Run().Results.Sessions[^1];

        // Assert: 7.5 kWh with 5 kW
        Assert.Equal((7500m, 0m), (decimal.Round(session.WithoutManager.Energy.Total, 6), session.WithoutManager.MissingEnergy));
        Assert.Equal((house.At(30), house.At(31.5)), (session.WithoutManager.StartedAt, session.WithoutManager.EndedAt));
    }

    [Theory]
    [InlineData(999, 6000)]
    [InlineData(1000, 3500)]
    public void WhenAnEarlierSessionIsShort_ThenItCountsFromOneKilowattHour(int shortEnergy, int expectedEnergy)
    {
        // Arrange
        var house = new ConstructedHouse(40)
            .AddCar(1, 1, 5, 6000m, 4000m).SetChargingPower(1, 6, 6.5, shortEnergy * 2).AddSession(1, 6, 7, shortEnergy, 4000m)
            .AddSession(1, 30, null, 0m, 0m);

        // Act
        var session = house.Run().Results.Sessions[^1];

        // Assert
        Assert.Equal(expectedEnergy, session.WithoutManager.Energy.Total, 6);
    }

    [Fact]
    public void WhenTheCarAlreadyGotMoreThanTheAverage_ThenItWantsWhatItGot()
    {
        // Arrange: it got 11 kWh so far and still charges.
        var house = new ConstructedHouse(6).SetChargingPower(1, 4, 6, 5500).AddSession(1, 4, null, 11000m, 5500m);

        // Act
        var session = house.Run().Results.Sessions.Single();

        // Assert
        Assert.Equal(11000m, session.WithoutManager.Energy.Total, 6);
    }

    [Theory]
    [InlineData(29.5, 0, 10000)]
    [InlineData(30, 0, 3000)]
    [InlineData(35, 5.5, 10000)]   // only 29.5 min of the pause are known
    [InlineData(35, 5, 3000)]
    public void WhenTheCarHasStoppedCharging_ThenItIsFullAfterHalfAnHour(double pauseMinutes, double gapMinutes, int expectedEnergy)
    {
        // Arrange: it got 3 kWh from 04:00 to 05:00.
        var end = 5 + pauseMinutes / 60;
        var house = new ConstructedHouse(end).SetChargingPower(1, 4, 5, 3000).AddSession(1, 4, null, 3000m).SetGap(end - gapMinutes / 60, end);

        // Act
        var session = house.Run().Results.Sessions.Single();

        // Assert
        Assert.Equal(expectedEnergy, session.WithManager.Energy.Total + session.WithManager.MissingEnergy, 6);
    }

    [Fact]
    public void WhenTheSessionEnds_ThenItsRealEnergyCounts()
    {
        // Arrange: the same car, once before and once after it was unplugged without charging.
        var open = new ConstructedHouse(11).SetPv(10, 11, 8000).AddSession(1, 8, null, 0m, 0m);
        var ended = new ConstructedHouse(12).SetPv(10, 12, 8000).AddSession(1, 8, 11, 0m, 0m);

        // Act
        var before = open.Run().Results;
        var after = ended.Run().Results;

        // Assert
        Assert.Equal((true, true, true), (before.IsPreliminary, before.Days.Single().IsPreliminary, before.Sessions.Single().IsPreliminary));
        Assert.Equal((false, false, false), (after.IsPreliminary, after.Days.Single().IsPreliminary, after.Sessions.Single().IsPreliminary));
        Assert.Equal((0m, 0m, 0m), (after.WithoutManager.Loads.Single().Energy.Total, after.Saving, after.WithManager.MissingEnergy));
    }

    [Fact]
    public void WhenASessionIsOpen_ThenItsDaysFromTheLocalPlugInOnArePreliminary()
    {
        // Arrange: in this time zone the car arrives at 01:00 of the third day.
        var house = new ConstructedHouse(96).AddCar(1, 10, 20, 11040m).AddSession(1, 47, null, 0m, 0m);
        house.Options = house.Options with { TimeZone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Zurich") };

        // Act
        var results = house.Run().Results;

        // Assert
        Assert.Equal([false, false, true, true, true], results.Days.Select(day => day.IsPreliminary));
        Assert.Equal([false, true], results.Sessions.Select(session => session.IsPreliminary));
    }
}
