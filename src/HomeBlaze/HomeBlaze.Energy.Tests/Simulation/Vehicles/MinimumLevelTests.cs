using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Loads.Vehicles;
using HomeBlaze.Energy.Results;
using HomeBlaze.Energy.Results.Profiles;
using HomeBlaze.Energy.Tests.Testing;
using static HomeBlaze.Energy.Tests.Testing.ResultDescription;

namespace HomeBlaze.Energy.Tests.Simulation.Vehicles;

/// <summary>
/// A car of 60 kWh that is plugged in from 20:00 to 18:00 of the next day, with 8 kW of sun from 10:00 to 16:00.
/// </summary>
public class MinimumLevelTests
{
    [Fact]
    public void WhenTheCarIsBelowItsMinimumAtNight_ThenItChargesUpToItAtOnceAndTheRestInTheSun()
    {
        // Arrange: the real car charges at once.
        var house = new ConstructedHouse(48).SetPv(34, 40, 8000).AddCar(1, 20, 42, 33_120m).AddVehicle(1, "Car").ReportLevel("Car", 18, 0.2m);

        // Act
        var results = house.Run().Results;

        // Assert: 10.5 points with the hysteresis are 7000 Wh from the charger, or 77 whole steps of 92 Wh. Then it goes down to the minimum power for
        // the stop delay of 5 min, as after a cloud.
        var session = results.Sessions.Single();
        Assert.Equal(
            [
                (house.At(20), house.At(20) + TimeSpan.FromMinutes(43.5), 4140m, 11040m, LoadReasonKind.BelowMinimumLevel),
                (house.At(20) + TimeSpan.FromMinutes(43.5), house.At(24), 0m, 0m, LoadReasonKind.WaitingForSurplus)
            ],
            results.DayProfiles[0].WithManager.Loads.Single().Periods
                .Select(period => (period.From, period.To, period.MinimumPower, period.MaximumPower, period.Reason!.Value)));
        Assert.Equal(
            [(0.2m, 0.311435m), (0.311435m, 0.311435m)],
            results.DayProfiles[0].WithManager.Loads.Single().Periods.Select(period => (period.LevelBefore!.Value, period.LevelAfter!.Value)));
        Assert.Equal((0.2m, 0.6968m), GetLevels(results.DayProfiles[0].Real.Loads.Single().Periods));
        Assert.Equal((7084m + 345m, 0m), (Round(session.WithManager.Energy.FromGrid), session.WithManager.MissingEnergy));
        Assert.Equal(33_120m - 7429m, Round(session.WithManager.Energy.FromPv));
        Assert.Equal(new SessionVehicle("Car", 0.2m, 0.3m), session.Vehicle);
        Assert.Equal((0.6968m, 0.6968m, 0.6968m), (session.Real.Level, session.WithoutManager.Level, session.WithManager.Level));
        Assert.Equal((1m, 0), (results.KnownLevelShare, results.Sessions.Count(session => session.IsBelowMinimumLevel)));
    }

    [Fact]
    public void WhenTheCarHasItsMinimum_ThenItOnlyChargesInTheSun()
    {
        // Arrange
        var house = CreateNight(energy: 30_000m).AddVehicle(1, "Car").ReportLevel("Car", 18, 0.3m);

        // Act
        var charging = house.Run().Results.Sessions.Single().WithManager;

        // Assert
        Assert.Equal((house.At(34) + TimeSpan.FromMinutes(5.5), 0m), (charging.StartedAt, charging.Energy.FromGrid));
    }

    [Theory]
    [InlineData(WhenUnknown.SurplusOnly, 34.0917)]
    [InlineData(WhenUnknown.Fast, 20)]
    public void WhenTheReadingIsOlderThanTheLastUnplugging_ThenTheLevelIsUnknown(WhenUnknown whenUnknown, double expectedStart)
    {
        // Arrange: the car before left at 19:00, and this one was measured at 18:00.
        var house = new ConstructedHouse(48).SetPv(34, 40, 8000).AddSession(1, 10, 19, 0m).AddSession(1, 20, 42, 30_000m)
            .AddVehicle(1, "Car", whenUnknown: whenUnknown).ReportLevel("Car", 18, 0.2m);

        // Act
        var results = house.Run().Results;

        // Assert
        var session = results.Sessions[1];
        Assert.Equal(house.At(expectedStart), session.WithManager.StartedAt);
        var periods = results.DayProfiles.SelectMany(day => day.WithManager.Loads.Single().Periods).Where(period => period.From >= house.At(20)).ToArray();
        Assert.Equal(whenUnknown == WhenUnknown.Fast, Array.Exists(periods, period => period.Reason == LoadReasonKind.UnknownLevel));
        Assert.DoesNotContain(periods, period => period.Reason == LoadReasonKind.BelowMinimumLevel || period.LevelBefore is not null || period.LevelAfter is not null);
        Assert.Equal((new SessionVehicle("Car", null, 0.3m), null), (session.Vehicle, session.WithManager.Level));
        Assert.Equal((0m, 0), (results.KnownLevelShare, results.Sessions.Count(session => session.IsBelowMinimumLevel)));
    }

    [Fact]
    public void WhenTheReadingIsFromBeforeTheSimulation_ThenTheLevelIsUnknown()
    {
        // Arrange: whether the car was driven since is not known.
        var house = CreateNight(energy: 30_000m).AddVehicle(1, "Car").ReportLevel("Car", -1, 0.2m);

        // Act
        var results = house.Run().Results;

        // Assert
        Assert.Null(results.Sessions.Single().Vehicle!.LevelAtPlugIn);
        Assert.Equal(0m, results.Sessions.Single().WithManager.Energy.FromGrid);
    }

    [Theory]
    [InlineData(WhenUnknown.SurplusOnly, 0)]
    [InlineData(WhenUnknown.Fast, 30_000)]
    public void WhenItIsNotClearWhichCarItIs_ThenTheLevelIsUnknown(WhenUnknown whenUnknown, int expectedGridEnergy)
    {
        // Arrange
        var house = CreateNight(energy: 30_000m).AddVehicle(1, "First").AddVehicle(1, "Second", whenUnknown: whenUnknown);

        // Act
        var session = house.Run().Results.Sessions.Single();

        // Assert
        Assert.Equal(expectedGridEnergy, Round(session.WithManager.Energy.FromGrid));
        Assert.Equal(new SessionVehicle(null, null, null), session.Vehicle);
    }

    [Fact]
    public void WhenNeverALevelIsKnown_ThenNothingChanges()
    {
        // Arrange
        var without = CreateNight(energy: 30_000m).Run().Results;
        var with = CreateNight(energy: 30_000m).AddVehicle(1, "Car").Run().Results;

        // Act
        var sessions = with.Sessions.Select(session => session with { Vehicle = null });

        // Assert
        Assert.Equal(Describe(without), Describe(with with { Sessions = [.. sessions] }));
        Assert.Null(without.KnownLevelShare);
    }

    [Fact]
    public void WhenACarIsConfigured_ThenTheHouseWithoutManagerStaysTheSame()
    {
        // Act
        var without = CreateNight(energy: 30_000m).Run().Results;
        var with = CreateNight(energy: 30_000m).AddVehicle(1, "Car").ReportLevel("Car", 18, 0.1m).Run().Results;

        // Assert
        Assert.Equal((Describe(without.Real), Describe(without.WithoutManager)), (Describe(with.Real), Describe(with.WithoutManager)));
        Assert.NotEqual(Describe(without.WithManager), Describe(with.WithManager));
    }

    [Fact]
    public void WhenTheCarLeavesBelowItsMinimum_ThenItIsCounted()
    {
        // Arrange: it needs 10 points, and the real one got 7.5 of them.
        var house = CreateNight(energy: 5_000m).AddVehicle(1, "Car").ReportLevel("Car", 18, 0.2m);

        // Act
        var results = house.Run().Results;

        // Assert
        Assert.Equal((0.275m, true), (results.Sessions.Single().WithManager.Level, results.Sessions.Single().IsBelowMinimumLevel));
        Assert.Equal((1, 0m), (results.Sessions.Count(session => session.IsBelowMinimumLevel), results.WithManager.MissingEnergy));
    }

    [Fact]
    public void WhenTheCarIsStillPluggedInBelowItsMinimum_ThenItIsNotCounted()
    {
        // Arrange
        var house = new ConstructedHouse(21).AddSession(1, 20.9, null, 0m, 0m).AddVehicle(1, "Car").ReportLevel("Car", 18, 0.1m);

        // Act
        var results = house.Run().Results;

        // Assert
        Assert.True(results.Sessions.Single().WithManager.Level < 0.3m);
        Assert.Equal(0, results.Sessions.Count(session => session.IsBelowMinimumLevel));
    }

    [Fact]
    public void WhenTheCarReportsItsLevelAfterThePlugIn_ThenTheManagerDoesNotKnowItBefore()
    {
        // Arrange: it reports at 22:00 that it has 20 %, and really starts to charge later.
        var house = CreateNight(energy: 30_000m).AddVehicle(1, "Car").ReportLevel("Car", 22, 0.2m);

        // Act
        var session = house.Run().Results.Sessions.Single();

        // Assert: the car really has 20 % from the plug in on.
        Assert.Equal(house.At(22), session.WithManager.StartedAt);
        Assert.Equal((0.2m, 7429m), (session.Vehicle!.LevelAtPlugIn, Round(session.WithManager.Energy.FromGrid)));
    }

    [Fact]
    public void WhenTheSimulatedCarHasChargedBeforeTheRealOneReports_ThenTheManagerReadsTheLevelOfTheSimulatedOne()
    {
        // Arrange: without a level it charges at once. The real one reports at 20:30 that it still has 20 %, the simulated one has 8.3 points more.
        var house = CreateNight(energy: 30_000m).AddVehicle(1, "Car", whenUnknown: WhenUnknown.Fast).ReportLevel("Car", 20.5, 0.2m);

        // Act
        var session = house.Run().Results.Sessions.Single();

        // Assert: 11.04 kW until the same level as when it was known from the beginning.
        Assert.Equal(7429m, Round(session.WithManager.Energy.FromGrid));
    }

    [Fact]
    public void WhenTheCarReportsAnotherLevelAfterThePlugIn_ThenTheManagerKnowsTheOldOneUntilThen()
    {
        // Arrange: 50 % on the way, 10 % when it arrived, which it reports at 22:00.
        var house = CreateNight(energy: 30_000m).AddVehicle(1, "Car").ReportLevel("Car", 18, 0.5m).ReportLevel("Car", 22, 0.1m);

        // Act
        var session = house.Run().Results.Sessions.Single();

        // Assert
        Assert.Equal((house.At(22), 0.1m), (session.WithManager.StartedAt, session.Vehicle!.LevelAtPlugIn));
    }

    [Fact]
    public void WhenTheMinimumIsAboveTheChargeLimit_ThenTheRequestEndsAtTheLimit()
    {
        // Arrange: without the limit, the manager would keep the full car at full power.
        var house = CreateNight(energy: 5_000m).AddVehicle(1, "Car", minimumLevel: 0.8m).ReportLevel("Car", 18, 0.5m, chargeLimit: 0.57m);

        // Act
        var results = house.Run().Results;

        // Assert: 7.5 points would be 57.5 %.
        Assert.Equal(0.57m, results.Sessions.Single().WithManager.Level);
        Assert.Contains(results.DayProfiles[0].WithManager.Loads.Single().Periods, period => period.Reason == LoadReasonKind.WaitingForSurplus);
    }

    [Fact]
    public void WhenTwoCarsWaitInAGroup_ThenTheEmptierOneStartsFirst()
    {
        // Arrange: enough sun for one car. The first one is plugged in longer.
        var house = new ConstructedHouse(48, chargerCount: 2).SetPv(34, 40, 5000)
            .AddSession(1, 20, 42, 10_000m).AddVehicle(1, "First").ReportLevel("First", 18, 0.6m)
            .AddSession(2, 21, 42, 10_000m).AddVehicle(2, "Second").ReportLevel("Second", 18, 0.4m);

        // Act
        var sessions = house.Run().Results.Sessions;

        // Assert
        Assert.True(sessions[1].WithManager.StartedAt < sessions[0].WithManager.StartedAt);
    }

    private static (decimal? First, decimal? Last) GetLevels(IReadOnlyList<LoadPeriod> periods) => (periods[0].LevelBefore, periods[^1].LevelAfter);

    private static ConstructedHouse CreateNight(decimal energy) => new ConstructedHouse(48).SetPv(34, 40, 8000).AddSession(1, 20, 42, energy);

    private static decimal Round(decimal energy) => decimal.Round(energy, 6);
}
