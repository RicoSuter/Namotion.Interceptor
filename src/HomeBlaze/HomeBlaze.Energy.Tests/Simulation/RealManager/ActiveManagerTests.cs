using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Results;
using HomeBlaze.Energy.Results.Profiles;
using HomeBlaze.Energy.Results.RealManager;
using HomeBlaze.Energy.Simulation.House;
using HomeBlaze.Energy.Simulation.Recording;
using HomeBlaze.Energy.Tests.Testing;

namespace HomeBlaze.Energy.Tests.Simulation.RealManager;

/// <summary>
/// The results of a manager that was really active, on days that are simple enough to calculate by hand. The sun gives 8 kW from 10:00 to 16:00, the house
/// needs 500 W, and 1 kWh costs 0.30 from the grid and earns 0.10 into it.
/// </summary>
public class ActiveManagerTests
{
    [Fact]
    public void WhenTheManagerWasActive_ThenTheRealDayIsTheOneWithTheManager()
    {
        // Arrange: the real manager lets the car charge 22.08 kWh from 11:00 on, not as early as the simulated one does.
        var house = CreateControlledDay().SetControlling(0, 24);

        // Act
        var results = house.Run().Results;

        // Assert: with manager 9 kWh are bought and 22.92 kWh sold, 9 * 0.30 - 22.92 * 0.10 = 0.408. Without it the car charges at 08:00 with 11.04 kW.
        AssertSame(results.Real, results.WithManager);
        Assert.Equal(0.408m, results.Real.Cost, 9);
        Assert.Equal(4.824m, results.WithoutManager.Cost, 9);
        Assert.Equal(4.416m, results.Saving, 9);

        var session = results.Sessions.Single();
        Assert.Equal(session.Real, session.WithManager);
        Assert.Equal((house.At(11), house.At(14.2)), (session.WithManager.StartedAt, session.WithManager.EndedAt));
        Assert.Equal((house.At(8), 22080m), (session.WithoutManager.StartedAt, session.WithoutManager.Energy.Total));
        Assert.Equal((1m, 1m), (session.ActiveShare, results.Days.Single().ActiveShare));
        Assert.Equal([new ActivePeriod(house.At(0), house.At(24))], results.ActivePeriods.ToArray());
    }

    [Fact]
    public void WhenTheHistoryDoesNotKnowTheControlForAWhile_ThenTheLastKnownOneGoesOn()
    {
        // Arrange: after a restart, history knows it only when it changes. It ends at 22:00, and a meter is missing at 09:00.
        var house = CreateControlledDay().SetControlling(0, 10).SetControlling(22, 24, isControlling: false).SetGap(9, 9.1);

        // Act
        var results = house.Run().Results;

        // Assert
        Assert.Equal([new ActivePeriod(house.At(0), house.At(22))], results.ActivePeriods.ToArray());
        Assert.Equal((1m, house.At(11)), (results.Sessions.Single().ActiveShare, results.Sessions.Single().WithManager.StartedAt));
    }

    [Fact]
    public void WhenTheHostWasDown_ThenThePeriodEndsThere()
    {
        // Arrange: nothing was recorded from 16:00 to 18:00, and the control is known again from 18:01 on.
        var house = CreateControlledDay().SetControlling(0, 16).SetGap(16, 18).SetControlling(18 + 1d / 60, 24);

        // Act
        var results = house.Run().Results;

        // Assert: until then, the last known state counts.
        Assert.Equal([new ActivePeriod(house.At(0), house.At(16)), new ActivePeriod(house.At(18), house.At(24))], results.ActivePeriods.ToArray());
        Assert.Equal(1m, results.Days.Single().ActiveShare);
    }

    [Fact]
    public void WhenTheManagerWasNeverActive_ThenTheRecordedControlChangesNothing()
    {
        // Arrange
        var (house, other) = (CreateControlledDay(), CreateControlledDay().SetControlling(0, 24, isControlling: false).SetMode(1, 0, 24, FlexibleLoadMode.Optimize));

        // Act
        var (results, otherResults) = (house.Run().Results, other.Run().Results);

        // Assert: the simulated manager starts the car at 10:05:30.
        Assert.Equal(ResultDescription.Describe(results), ResultDescription.Describe(otherResults));
        Assert.Equal(house.At(10).AddMinutes(5.5), results.Sessions.Single().WithManager.StartedAt);
        Assert.Equal((0m, 0m), (results.Sessions.Single().ActiveShare, results.Days.Single().ActiveShare));
        Assert.Empty(results.ActivePeriods);
    }

    [Fact]
    public void WhenTheManagerIsSwitchedOnBetweenTwoDays_ThenEachDaySaysWhichVariantWasReal()
    {
        // Arrange: on the first day the car charges at once, on the second one the manager lets it wait until 11:00.
        var house = CreateHouse(48).SetPv(34, 40, 8000).AddCar(1, 8, 20, 22080m).AddSession(1, 32, 44, 22080m, 6900m).ChangeSession(HoldBack);
        house.SetChargingPower(1, 35, 38.2, 6900).SetControlling(24, 48);

        // Act
        var results = house.Run().Results;

        // Assert
        Assert.Equal([0m, 1m], results.Days.Select(day => day.ActiveShare));
        Assert.Equal([0m, 1m], results.Sessions.Select(session => session.ActiveShare));
        AssertSame(results.Days[0].Real, results.Days[0].WithoutManager);
        AssertSame(results.Days[1].Real, results.Days[1].WithManager);
        Assert.Equal([new ActivePeriod(house.At(24), house.At(48))], results.ActivePeriods.ToArray());

        // 4.416 on each of both days.
        Assert.Equal(8.832m, results.Saving, 9);
        Assert.Equal((0m, 0m, 0m), (ModelDeviation.Create(results).Cost, ModelDeviation.Create(results).ImportedEnergy, ModelDeviation.Create(results).ExportedEnergy));
    }

    [Fact]
    public void WhenTheSimulationHasAnError_ThenItCancelsOutInTheSavingAndShowsInTheDeviation()
    {
        // Arrange: the real house uses 50 W that no meter explains.
        var house = CreateControlledDay().SetControlling(0, 24);

        // Act
        var (exact, inexact) = (house.Run().Results, house.Run(gridError: 50).Results);

        // Assert: 24 h * 50 W are 1.2 kWh of the 9 kWh that are bought and 22.92 kWh that are sold, 0.9 kWh without sun and 0.3 kWh with it.
        Assert.Equal(exact.Saving, inexact.Saving);
        Assert.Equal(-0.9m / 9.9m, ModelDeviation.Create(inexact).ImportedEnergy, 9);
        Assert.Equal(0.3m / 22.62m, ModelDeviation.Create(inexact).ExportedEnergy, 9);
    }

    [Fact]
    public void WhenTheManagerIsSwitchedOffWhileTheCarCharges_ThenTheSimulatedOneGoesOnWithWhatTheCarStillWants()
    {
        // Arrange: from 11:00 to 12:00 the car follows the real manager with 6.9 kW. Without it, the car takes the other 15.18 kWh at once with 11.04 kW.
        var house = CreateHouse(24).AddSession(1, 8, 20, 22080m);
        house.SetChargingPower(1, 11, 12, 6900).SetChargingPower(1, 12, 12 + 15.18 / 11.04, 11040).SetControlling(0, 12).SetControlling(12, 24, isControlling: false);

        // Act
        var results = house.Run().Results;

        // Assert: the simulated manager sees 7.4 kW of surplus, so the car goes on with 6.9 kW and is not cut off.
        var session = results.Sessions.Single();
        Assert.Equal((house.At(11), house.At(14.2)), (session.WithManager.StartedAt, session.WithManager.EndedAt));
        Assert.Equal(new EnergySplit(22080m, 0m, 0m), Round(session.WithManager.Energy));
        Assert.Equal(0m, session.WithManager.MissingEnergy);
        Assert.Equal(4m / 12m, session.ActiveShare, 9);
        Assert.Equal([new ActivePeriod(house.At(0), house.At(12))], results.ActivePeriods.ToArray());
    }

    [Fact]
    public void WhenTheManagerIsSwitchedOnAfterTheCarWasFull_ThenTheSimulatedOneStillChargesItWithTheSun()
    {
        // Arrange: the real car charges at once at 08:00, and the manager is switched on at 09:00 and 10 min before the car is full.
        var house = CreateHouse(24).AddCar(1, 8, 20, 11040m).SetControlling(8 + 5d / 6, 24);

        // Act
        var results = house.Run().Results;

        // Assert: in these 10 min it follows the real car with 1.84 kWh from the grid. Then nothing is missing, and all of it comes from the sun.
        var session = results.Sessions.Single();
        Assert.Equal((new EnergySplit(9200m, 0m, 1840m), 0m), (Round(session.WithManager.Energy), session.WithManager.MissingEnergy));
        Assert.Equal((house.At(8 + 5d / 6), house.At(10).AddMinutes(5.5 + 80)), (session.WithManager.StartedAt, session.WithManager.EndedAt));
        Assert.Equal(9.2m * 0.2m, results.Saving, 9);
    }

    [Fact]
    public void WhenAShortTimeIsMissingAfterARestart_ThenTheCarStillFollowsTheRealOne()
    {
        // Arrange: the manager lets the car charge from 08:00 on, as the owner wants it, and is not known to be active for a minute. The simulated one does
        // not charge without sun.
        var house = CreateHouse(24).AddSession(1, 8, 20, 22080m, 6900m).SetChargingPower(1, 8, 11.2, 6900);
        house.SetControlling(0, 9).SetControlling(9, 9 + 1d / 60, isControlling: false).SetControlling(9 + 1d / 60, 24);

        // Act
        var session = house.Run().Results.Sessions.Single();

        // Assert: in this minute, the simulated manager reduces the car to 4.14 kW. It makes up for it when the real car is full.
        Assert.Equal((house.At(8), 0m), (session.WithManager.StartedAt, decimal.Round(session.WithManager.MissingEnergy, 6)));
        Assert.Equal(session.Real.Energy.FromGrid - (6900m - 4140m) / 60m, session.WithManager.Energy.FromGrid, 6);
        Assert.Equal(session.Real.Energy.Total, session.WithManager.Energy.Total, 6);
    }

    [Fact]
    public void WhenTheSimulatedCarIsAheadAtTheSwitch_ThenItNeverGetsMoreThanTheRealOne()
    {
        // Arrange: the real car waits by itself until 13:00, the simulated one charges from 10:05:30 on with 6.9 kW.
        var house = CreateHouse(24).AddSession(1, 8, 20, 22080m);
        house.SetChargingPower(1, 13, 15, 11040).SetControlling(12, 24);

        // Act
        var session = house.Run().Results.Sessions.Single();

        // Assert
        Assert.Equal((22080m, 0m), (decimal.Round(session.WithManager.Energy.Total, 6), decimal.Round(session.WithManager.MissingEnergy, 6)));
        Assert.Equal(house.At(10).AddMinutes(5.5), session.WithManager.StartedAt);
    }

    [Theory]
    [InlineData(null, null, 11040)]
    [InlineData(7360, true, 7360)]
    [InlineData(5000, false, 11040)]
    [InlineData(4600, true, 6900)]
    public void WhenTheManagerHeldTheCarBack_ThenItChargesWithoutManagerLikeBefore(int? earlierPower, bool? isEarlierKnown, int expectedPower)
    {
        // Arrange: on the day before, the car was there for two hours. With the manager it never got more than 6.9 kW.
        var house = CreateHouse(48);
        if (earlierPower is { } power)
        {
            house.AddCar(1, 8, 12, 2m * power, power).ChangeSession(session => session with { IsMaximumPowerKnown = isEarlierKnown!.Value });
        }

        house.AddSession(1, 32, 44, 22080m, 6900m).ChangeSession(HoldBack).SetChargingPower(1, 35, 38.2, 6900).SetControlling(24, 48);

        // Act
        var charging = house.Run().Results.Sessions[^1].WithoutManager;

        // Assert
        Assert.Equal(house.At(32).AddHours((double)Math.Ceiling(22080m / expectedPower * 120m) / 120), charging.EndedAt);
    }

    [Theory]
    [InlineData(0, 10000)]
    [InlineData(4140, 6900)]
    public void WhenThePluggedInCarStoppedLongAgo_ThenItIsOnlyFullWhenTheManagerLetItCharge(double requestedPower, int wantedEnergy)
    {
        // Arrange: it charged 6.9 kWh from 11:00 to 12:00 and draws nothing since.
        var house = new ConstructedHouse(14).AddSession(1, 8, null, 6900m, 6900m).SetChargingPower(1, 11, 12, 6900).SetControlling(0, 14);
        house.SetRequest(1, 11, 12, 6900, LoadReasonKind.OnSurplus).SetRequest(1, 12, 14, requestedPower, LoadReasonKind.OnSurplus);

        // Act
        var session = house.Run().Results.Sessions.Single().WithoutManager;

        // Assert: without earlier sessions, a car that is not full wants 10 kWh.
        Assert.Equal(wantedEnergy, session.Energy.Total + session.MissingEnergy, 6);
    }

    [Theory]
    [InlineData(FlexibleLoadMode.Normal, LoadReasonKind.Normal)]
    [InlineData(FlexibleLoadMode.Fast, LoadReasonKind.Fast)]
    public void WhenTheOwnerChargedAtOnceWhileTheManagerWasActive_ThenNothingIsSaved(FlexibleLoadMode mode, LoadReasonKind reason)
    {
        // Arrange
        var house = CreateHouse(24).AddCar(1, 8, 20, 22080m).SetControlling(0, 24).SetMode(1, 0, 24, mode).SetRequest(1, 8, 20, 11040, reason);

        // Act
        var results = house.Run().Results;

        // Assert
        AssertSame(results.WithoutManager, results.WithManager);
        Assert.Equal(0m, results.Saving);
    }

    [Fact]
    public void WhenTheModeWasOffForAnHour_ThenOnlyThisHourIsSimulatedSo()
    {
        // Arrange: an automation switches the load off from 12:00 to 13:00. In the sun the car gets 6.9 kW.
        var house = CreateHouse(24).AddSession(1, 8, 20, 22080m).SetChargingPower(1, 8, 10, 11040);
        house.SetMode(1, 0, 12, FlexibleLoadMode.Optimize).SetMode(1, 12, 13, FlexibleLoadMode.Off).SetMode(1, 13, 13.5, FlexibleLoadMode.Optimize);

        // Act: what is configured now does not matter, also not for the time after 13:30, where no mode is known.
        var results = new[] { FlexibleLoadMode.Optimize, FlexibleLoadMode.Off, FlexibleLoadMode.Normal }
            .Select(mode => house.ChangeLoad(1, load => load with { Mode = mode }).Run()).ToArray();

        // Assert: 12:00 - 10:05:30 = 114.5 min before the pause. The minimum off time of 10 min is over at 13:00, but a load that was off needs the
        // start delay of 5 min again.
        Assert.All(results, update => Assert.Equal(ResultDescription.Describe(results[0]), ResultDescription.Describe(update)));
        var charging = results[0].Results.Sessions.Single().WithManager;
        Assert.Equal((house.At(10).AddMinutes(5.5), 0m), (charging.StartedAt, charging.MissingEnergy));
        Assert.Equal(house.At(13).AddMinutes(5 + 192 - 114.5), charging.EndedAt);
        Assert.Equal(0m, house.ChangeLoad(1, load => load with { Mode = FlexibleLoadMode.Optimize }).Run().Results.Days.Single().ActiveShare);
    }

    [Fact]
    public void WhenNoModeIsRecorded_ThenThePresentOneCounts()
    {
        // Arrange: the mode is recorded from 12:00 on.
        var house = CreateHouse(24).AddSession(1, 8, 20, 22080m).SetChargingPower(1, 8, 10, 11040).SetMode(1, 12, 24, FlexibleLoadMode.Off);

        // Act
        var results = house.Run().Results;

        // Assert
        Assert.Equal(house.At(10).AddMinutes(5.5), results.Sessions.Single().WithManager.StartedAt);
        Assert.Equal(house.At(12), results.Sessions.Single().WithManager.EndedAt);
    }

    [Fact]
    public void WhenTheManagerGaveReasons_ThenThePeriodsOfTheCarHaveThem()
    {
        // Arrange
        var house = CreateControlledDay().SetControlling(0, 23);
        house.SetRequest(1, 8, 10.9, 0, LoadReasonKind.WaitingForSurplus).SetRequest(1, 10.9, 11, 0, LoadReasonKind.StartingSoon);
        house.SetRequest(1, 11, 12, 4140, LoadReasonKind.OnSurplus).SetRequest(1, 12, 13, 6900, LoadReasonKind.OnSurplus);
        house.SetRequest(1, 13, 13.1, 4140, LoadReasonKind.StoppingSoon).SetRequest(1, 13.1, 20, 6900, LoadReasonKind.OnSurplus);

        // Act
        var profile = house.Run().Results.DayProfiles.Single();

        // Assert: the simulated car does the same as the real one.
        Assert.Equal(
            [
                (house.At(8), house.At(11), LoadReasonKind.WaitingForSurplus, false),
                (house.At(11), house.At(14.2), LoadReasonKind.OnSurplus, true),
                (house.At(14.2), house.At(20), LoadReasonKind.OnSurplus, false)
            ],
            GetPeriods(profile.Real));
        Assert.Equal(GetPeriods(profile.Real), GetPeriods(profile.WithManager));
    }

    [Fact]
    public void WhenTheManagerIsSwitchedOffWhileTheCarCharges_ThenANewPeriodBegins()
    {
        // Arrange
        var house = CreateControlledDay().SetControlling(0, 12).SetControlling(12, 24, isControlling: false).SetRequest(1, 8, 20, 6900, LoadReasonKind.OnSurplus);

        // Act
        var periods = GetPeriods(house.Run().Results.DayProfiles.Single().Real);

        // Assert
        Assert.Equal((house.At(11), house.At(12), LoadReasonKind.OnSurplus, true), periods[1]);
        Assert.Equal((house.At(12), house.At(14.2), null, true), periods[2]);
    }

    [Fact]
    public void WhenTheManagerIsSwitchedOff_ThenEveryVariantHasItsPeriodsBeforeAndAfterIt()
    {
        // Arrange: without the manager, the car charges at once from 08:00 on.
        var house = CreateControlledDay().SetControlling(0, 9).SetControlling(9, 24, isControlling: false);

        // Act
        var profile = house.Run().Results.DayProfiles.Single();

        // Assert: a page can show each variant in the time in which it answers something.
        Assert.Equal([house.At(8), house.At(9)], GetStarts(profile.WithoutManager)[..2]);
        Assert.Equal([house.At(8), house.At(9)], GetStarts(profile.Real)[..2]);
        Assert.Equal([house.At(8), house.At(9)], GetStarts(profile.WithManager)[..2]);
        Assert.True(profile.WithoutManager.Loads.Single().Periods[0].IsCharging);
        Assert.Equal(11040f, profile.WithoutManager.Loads.Single().Power[8 * 12 + 1]);
    }

    private static DateTimeOffset[] GetStarts(VariantProfile profile) => [.. profile.Loads.Single().Periods.Select(period => period.From)];

    [Fact]
    public void WhenAReasonLastsOverMidnight_ThenBothDaysBeginWithIt()
    {
        // Arrange
        var house = CreateHouse(48).AddSession(1, 20, 44, 0m).SetControlling(0, 48).SetRequest(1, 20, 44, 0, LoadReasonKind.WaitingForSurplus);

        // Act
        var profiles = house.Run().Results.DayProfiles;

        // Assert
        Assert.Equal((house.At(20), house.At(24), LoadReasonKind.WaitingForSurplus, false), Assert.Single(GetPeriods(profiles[0].Real)));
        Assert.Equal((house.At(24), house.At(44), LoadReasonKind.WaitingForSurplus, false), Assert.Single(GetPeriods(profiles[1].Real)));
    }

    private static (DateTimeOffset From, DateTimeOffset To, LoadReasonKind? Reason, bool IsCharging)[] GetPeriods(VariantProfile profile) =>
        [.. profile.Loads.Single().Periods.Select(period => (period.From, period.To, period.Reason, period.IsCharging))];

    // A car that the real manager lets charge 22.08 kWh from 11:00 on with 6.9 kW.
    private static ConstructedHouse CreateControlledDay() =>
        CreateHouse(24).AddSession(1, 8, 20, 22080m, 6900m).ChangeSession(HoldBack).SetChargingPower(1, 11, 14.2, 6900);

    private static ChargingSession HoldBack(ChargingSession session) => session with { IsMaximumPowerKnown = false };

    private static ConstructedHouse CreateHouse(double hours) => new ConstructedHouse(hours).SetBaseLoad(0, hours, 500).SetPv(10, 16, 8000);

    private static EnergySplit Round(EnergySplit energy) =>
        new(decimal.Round(energy.FromPv, 6), decimal.Round(energy.FromBattery, 6), decimal.Round(energy.FromGrid, 6));

    private static void AssertSame(EnergyTotals expected, EnergyTotals actual)
    {
        Assert.Equal(expected.ImportedEnergy, actual.ImportedEnergy, 6);
        Assert.Equal(expected.ExportedEnergy, actual.ExportedEnergy, 6);
        Assert.Equal(expected.Cost, actual.Cost, 9);
        Assert.Equal(expected.BatteryChange, actual.BatteryChange, 6);
        Assert.Equal(expected.Loads.Single().Energy.Total, actual.Loads.Single().Energy.Total, 6);
    }
}
