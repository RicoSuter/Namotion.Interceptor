using System.Collections.Immutable;
using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Results;
using HomeBlaze.Energy.Results.Profiles;
using HomeBlaze.Energy.Simulation.House;
using HomeBlaze.Energy.Tests.Testing;

namespace HomeBlaze.Energy.Tests.Results;

/// <summary>
/// The periods of cars on constructed days. Without other settings a car needs 4140 W to start, and 100 W residual power stay unused.
/// </summary>
public class LoadPeriodTests
{
    private const double Minute = 1d / 60d;

    [Fact]
    public void WhenACarFollowsTheSun_ThenItsChargingIsOnePeriodWithTheLowestAndHighestPower()
    {
        // Arrange: the sun is enough for 6900 W, and later for 4830 W.
        var house = new ConstructedHouse(24).SetPv(10, 12, 7100).SetPv(12, 16, 5000).AddSession(1, 7, 19, 60000m);

        // Act
        var periods = GetPeriods(house, day => day.WithManager);

        // Assert: a decision sees the sun of the step before, and the car stops 5 min after it is gone.
        Assert.Equal(
            [
                (house.At(7), house.At(10 + 5.5 * Minute), LoadReasonKind.WaitingForSurplus, 0m, 0m),
                (house.At(10 + 5.5 * Minute), house.At(16 + 5.5 * Minute), LoadReasonKind.OnSurplus, 4140m, 6900m),
                (house.At(16 + 5.5 * Minute), house.At(19), LoadReasonKind.WaitingForSurplus, 0m, 0m)
            ],
            periods.Select(Describe));
        Assert.Equal([false, true, false], periods.Select(period => period.IsCharging));
    }

    [Fact]
    public void WhenTheSunShinesAtThePlugIn_ThenTheCarDoesNotWaitForTheSurplusButForTheDelay()
    {
        // Arrange: the sun goes after 2 min and comes back an hour later.
        var house = new ConstructedHouse(12).SetPv(8, 9 + 2 * Minute, 8000).SetPv(10, 11, 8000).AddSession(1, 9, 11, 60000m);

        // Act
        var periods = GetPeriods(house, day => day.WithManager);

        // Assert
        Assert.Equal([LoadReasonKind.StartingSoon, LoadReasonKind.WaitingForSurplus, LoadReasonKind.OnSurplus], periods.Select(period => period.Reason));
        Assert.Equal(house.At(9 + 2.5 * Minute), periods[0].To);
    }

    [Fact]
    public void WhenTheReasonChanges_ThenANewPeriodBeginsAlsoWithTheSamePower()
    {
        // Arrange: without surplus, the charger keeps its lowest power.
        var house = new ConstructedHouse(14).SetPv(10, 12, 4300).AddSession(1, 10, 14, 60000m)
            .ChangeLoad(1, load => load with { Options = load.Options with { WhenNoSurplus = WhenNoSurplus.Minimum } });

        // Act
        var periods = GetPeriods(house, day => day.WithManager);

        // Assert
        Assert.Contains(periods, period => period is { Reason: LoadReasonKind.OnSurplus, MaximumPower: 4140m });
        Assert.Equal((LoadReasonKind.KeptAtMinimum, 4140m, 4140m), (periods[^1].Reason, periods[^1].MinimumPower, periods[^1].MaximumPower));
        AssertWithoutGap(periods);
    }

    [Fact]
    public void WhenARealCarChanges_ThenEveryPowerThatLastsIsAPeriodWithoutAReason()
    {
        // Arrange: 2 min with another power are too short at the start of the charging, and 5 % less are no change.
        var house = new ConstructedHouse(12)
            .SetChargingPower(1, 8, 8 + 2 * Minute, 3000)
            .SetChargingPower(1, 8 + 2 * Minute, 9, 11000)
            .SetChargingPower(1, 9, 10, 10500)
            .SetChargingPower(1, 10, 11, 5000)
            .AddSession(1, 7, 11.5, 30000m);

        // Act
        var periods = GetPeriods(house, day => day.Real);

        // Assert
        Assert.Equal(
            [
                (house.At(7), house.At(8), null, 0m, 0m),
                (house.At(8), house.At(8 + 5 * Minute), null, 3000m, 11000m),
                (house.At(8 + 5 * Minute), house.At(10), null, 10500m, 11000m),
                (house.At(10), house.At(11), null, 5000m, 5000m),
                (house.At(11), house.At(11.5), null, 0m, 0m)
            ],
            periods.Select(Describe));
    }

    [Fact]
    public void WhenTheChargingStartsAndStopsWithinAStep_ThenThePowerOfTheseStepsIsNotTheLowestOne()
    {
        // Arrange
        var house = new ConstructedHouse(12)
            .SetChargingPower(1, 8, 8 + 0.5 * Minute, 1000)
            .SetChargingPower(1, 8 + 0.5 * Minute, 9, 11000)
            .SetChargingPower(1, 9, 9 + 0.5 * Minute, 2000)
            .AddSession(1, 7, 11, 30000m);

        // Act
        var charging = GetPeriods(house, day => day.Real).Where(period => period.IsCharging).ToArray();

        // Assert
        Assert.Equal((house.At(8), 11000m), (charging[0].From, charging[0].MinimumPower));
        Assert.Equal(house.At(9 + 0.5 * Minute), charging[^1].To);
    }

    [Fact]
    public void WhenACarStaysOverMidnight_ThenEveryDayHasItsOwnPeriods()
    {
        // Arrange
        var house = new ConstructedHouse(48).SetChargingPower(1, 20, 26, 10000).AddSession(1, 20, 30, 60000m);

        // Act
        var periods = house.Run().Results.DayProfiles.Select(day => day.Real.Loads.Single().Periods).ToArray();

        // Assert
        Assert.Equal([(house.At(20), house.At(24))], periods[0].Select(period => (period.From, period.To)));
        Assert.Equal([(house.At(24), house.At(26)), (house.At(26), house.At(30))], periods[1].Select(period => (period.From, period.To)));
        Assert.Equal(20000m, periods[1][0].Energy.Total, 9);
    }

    [Fact]
    public void WhenValuesAreMissing_ThenOnlyALongGapEndsAPeriod()
    {
        // Arrange
        var house = new ConstructedHouse(12).AddSession(1, 7, 11, 5000m).SetGap(8, 8 + 4 * Minute).SetGap(9, 9 + 20 * Minute);

        // Act
        var periods = GetPeriods(house, day => day.Real);

        // Assert
        Assert.Equal([(house.At(7), house.At(9)), (house.At(9 + 20 * Minute), house.At(11))], periods.Select(period => (period.From, period.To)));
    }

    [Fact]
    public void WhenAnotherCarFollowsAtOnce_ThenItHasItsOwnPeriod()
    {
        // Arrange
        var house = new ConstructedHouse(12).AddSession(1, 7, 9, 5000m).AddSession(1, 9, 11, 5000m);

        // Act
        var periods = GetPeriods(house, day => day.Real);

        // Assert
        Assert.Equal([(house.At(7), house.At(9)), (house.At(9), house.At(11))], periods.Select(period => (period.From, period.To)));
    }

    [Fact]
    public void WhenNoCarIsPluggedIn_ThenThereAreNoPeriods()
    {
        // Arrange
        var house = new ConstructedHouse(12, chargerCount: 2).SetPv(8, 12, 9000).AddSession(2, 8, 10, 5000m);

        // Act
        var loads = house.Run().Results.DayProfiles.Single().WithManager.Loads;

        // Assert
        Assert.Empty(loads[0].Periods);
        Assert.Equal((house.At(8), house.At(10)), (loads[1].Periods[0].From, loads[1].Periods[^1].To));
    }

    [Fact]
    public void WhenTheModeLeavesThePowerToTheCharger_ThenThePeriodHasThePowerThatTheCarDraws()
    {
        // Arrange
        var house = new ConstructedHouse(2).AddSession(1, 1, 2, 5000m, maximumPower: 7000m).ChangeLoad(1, load => load with { Mode = FlexibleLoadMode.Normal });

        // Act
        var periods = GetPeriods(house, day => day.WithManager);

        // Assert
        Assert.Equal((LoadReasonKind.Normal, 7000m), (periods[0].Reason, periods[0].MaximumPower));
        Assert.False(periods[^1].IsCharging);
    }

    [Fact]
    public void WhenACarCharges_ThenItsPeriodsHaveTheEnergyAndCostOfItsSession()
    {
        // Arrange: from the sun, the battery and the grid, over midnight.
        var house = new ConstructedHouse(48)
            .SetBaseLoad(0, 48, 500).SetPv(8, 16, 6000).SetPv(16, 17, 2000).SetPv(32, 40, 5000)
            .AddCar(1, 14, 41, 66240m);
        house.RecordBattery(new BatteryOptions(10000m, 0.1m, 5000m, 5000m, 0.9m), initialLevel: 0.4m);

        // Act
        var results = house.Run().Results;

        // Assert
        var session = results.Sessions.Single();
        foreach (var (charging, select) in new (SessionCharging, Func<DayProfile, VariantProfile>)[]
        {
            (session.Real, day => day.Real),
            (session.WithManager, day => day.WithManager)
        })
        {
            var periods = results.DayProfiles.SelectMany(day => select(day).Loads.Single().Periods).ToArray();
            var costs = periods.Select(period => period.GetCost(results.AverageImportPrice)).ToArray();
            Assert.Equal(charging.Energy.FromPv, periods.Sum(period => period.Energy.FromPv), 9);
            Assert.Equal(charging.Energy.FromBattery, periods.Sum(period => period.Energy.FromBattery), 9);
            Assert.Equal(charging.Energy.FromGrid, periods.Sum(period => period.Energy.FromGrid), 9);
            Assert.Equal(charging.Cost.FromPv, costs.Sum(cost => cost.FromPv), 9);
            Assert.Equal(charging.Cost.FromBattery, costs.Sum(cost => cost.FromBattery), 9);
            Assert.Equal(charging.Cost.FromGrid, costs.Sum(cost => cost.FromGrid), 9);
            Assert.True(charging.Energy is { FromPv: > 0m, FromBattery: > 0m });
        }
    }

    private static ImmutableArray<LoadPeriod> GetPeriods(ConstructedHouse house, Func<DayProfile, VariantProfile> select) =>
        select(house.Run().Results.DayProfiles.Single()).Loads.Single().Periods;

    private static (DateTimeOffset From, DateTimeOffset To, LoadReasonKind? Reason, decimal MinimumPower, decimal MaximumPower) Describe(LoadPeriod period) =>
        (period.From, period.To, period.Reason, period.MinimumPower, period.MaximumPower);

    private static void AssertWithoutGap(ImmutableArray<LoadPeriod> periods) =>
        Assert.Equal(periods.Skip(1).Select(period => period.From), periods.SkipLast(1).Select(period => period.To));
}
