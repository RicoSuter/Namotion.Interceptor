using System.Collections.Immutable;
using System.Globalization;
using HomeBlaze.Energy.Simulation.House;
using HomeBlaze.Samples.Charging;
using HomeBlaze.Samples.Simulation;

namespace HomeBlaze.Samples.Tests.Simulation;

public class HouseModelTests
{
    private const int Seed = 7;
    private const string DayCar = "Day";
    private const string EveningCar = "Evening";
    private static readonly DateTimeOffset Midnight = new(2026, 4, 13, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void WhenTheHouseRunsForTwoWeeks_ThenTheFlowsBalanceInEveryMinute()
    {
        // Arrange
        var model = CreateModel(sharedCableCurrent: 16m);

        // Act
        var minutes = Run(model, Midnight, Midnight.AddDays(14));

        // Assert: what comes from the grid is what PV and battery leave, and the battery never works against the house.
        Assert.All(minutes, minute => Assert.Equal(
            minute.Flows.HouseholdPower + minute.Flows.ChargingPowers.Values.Sum() - minute.Flows.PvPower - minute.Flows.BatteryPower,
            minute.Flows.GridPower));
        Assert.DoesNotContain(minutes, minute => minute.Flows.GridPower > 1m && minute.Flows.BatteryPower < 0m);
        Assert.Contains(minutes, minute => minute.Flows.GridPower < -3000m);
        Assert.Contains(minutes, minute => minute.Flows.GridPower > 3000m);
        Assert.Contains(minutes, minute => minute.Flows.BatteryPower < -3000m);
    }

    [Fact]
    public void WhenTheHouseRuns_ThenItsCountersAddUpThePowers()
    {
        // Arrange
        var model = CreateModel();

        // Act
        var minutes = Run(model, Midnight, Midnight.AddDays(2));

        // Assert
        var flows = minutes.Select(minute => minute.Flows).ToArray();
        var (first, last) = (minutes[0].State, minutes[^1].State);
        var until = model.Advance(last, last.Time.AddMinutes(1), isCloudy: false);
        Assert.Equal(flows.Sum(flow => Math.Max(0m, flow.GridPower)) / 60m, until.ImportedEnergy - first.ImportedEnergy, 3);
        Assert.Equal(flows.Sum(flow => Math.Max(0m, -flow.GridPower)) / 60m, until.ExportedEnergy - first.ExportedEnergy, 3);
        Assert.Equal(flows.Sum(flow => flow.PvPower) / 60m, until.ProducedEnergy - first.ProducedEnergy, 3);
        Assert.Equal(flows.Sum(flow => flow.HouseholdPower) / 60m, until.HouseholdEnergy - first.HouseholdEnergy, 3);
    }

    [Fact]
    public void WhenTheHouseIsStartedTwice_ThenItLivesTheSameDays()
    {
        // Act
        var first = Run(CreateModel(), Midnight, Midnight.AddDays(3));
        var second = Run(CreateModel(), Midnight, Midnight.AddDays(3));

        // Assert
        Assert.Equal(first.Select(minute => minute.Flows.GridPower), second.Select(minute => minute.Flows.GridPower));
    }

    [Fact]
    public void WhenTwoWeeksArePast_ThenTheSameDaysComeAgain()
    {
        // Arrange
        var model = CreateModel();

        // Act
        var first = Run(model, Midnight, Midnight.AddDays(1));
        var second = Run(model, Midnight.AddDays(14), Midnight.AddDays(15));

        // Assert
        Assert.Equal(first.Select(minute => minute.Flows.PvPower), second.Select(minute => minute.Flows.PvPower));
        Assert.Equal(first.Select(minute => minute.Flows.HouseholdPower), second.Select(minute => minute.Flows.HouseholdPower));
    }

    [Fact]
    public void WhenTheHouseAdvancesInSmallSteps_ThenItGetsToTheSameState()
    {
        // Arrange
        var model = CreateModel();
        var start = model.Start(Midnight);
        var until = Midnight.AddHours(15);

        // Act
        var inOneStep = model.Advance(start, until, isCloudy: false);
        var inSmallSteps = start;
        while (inSmallSteps.Time < until)
        {
            inSmallSteps = model.Advance(inSmallSteps, inSmallSteps.Time.AddSeconds(5), isCloudy: false);
        }

        // Assert
        Assert.Equal(inOneStep.House.BatteryLevel, inSmallSteps.House.BatteryLevel, 3);
        Assert.Equal(inOneStep.ProducedEnergy, inSmallSteps.ProducedEnergy, 1);
        Assert.Equal(inOneStep.Chargers[DayCar].ChargedEnergy, inSmallSteps.Chargers[DayCar].ChargedEnergy, 1);
    }

    [Fact]
    public void WhenACloudIsThere_ThenThePvProducesLess()
    {
        // Arrange
        var model = CreateModel(cloudiness: 0m);
        var noon = model.Advance(model.Start(Midnight), Midnight.AddHours(13), isCloudy: false);

        // Act
        var clear = model.GetFlows(noon, isCloudy: false);
        var cloudy = model.GetFlows(noon, isCloudy: true);

        // Assert
        Assert.Equal(8500m, clear.PvPower);
        Assert.Equal(1700m, cloudy.PvPower);
        Assert.Equal(0m, model.GetFlows(model.Start(Midnight), isCloudy: false).PvPower);
    }

    [Fact]
    public void WhenACarArrives_ThenItChargesUntilItIsFullAndStaysPluggedIn()
    {
        // Arrange
        var model = CreateModel();
        var state = model.Start(Midnight);

        // Act
        var before = model.Advance(state, Midnight.AddHours(9).AddMinutes(-1), isCloudy: false);
        var charging = model.Advance(before, Midnight.AddHours(9), isCloudy: false);
        var full = model.Advance(charging, Midnight.AddHours(12), isCloudy: false);
        var left = model.Advance(full, Midnight.AddHours(17), isCloudy: false);

        // Assert: 12 kWh for a car of 60 kWh with 3 x 230 V x 16 A, of which 10 % are lost.
        var charger = model.Options.Chargers.Single(charger => charger.Name == DayCar);
        Assert.False(before.Chargers[DayCar].IsPluggedIn);
        Assert.Equal((true, 0.82m), (charging.Chargers[DayCar].IsPluggedIn, charging.Chargers[DayCar].GetChargeLevel(charger)));
        Assert.Equal(11040m, model.GetFlows(charging, isCloudy: false).ChargingPowers[DayCar]);
        Assert.Equal((true, 1m), (full.Chargers[DayCar].IsPluggedIn, full.Chargers[DayCar].GetChargeLevel(charger)));
        Assert.Equal(0m, model.GetFlows(full, isCloudy: false).ChargingPowers[DayCar]);
        Assert.Equal(12_000m, full.Chargers[DayCar].ChargedEnergy - before.Chargers[DayCar].ChargedEnergy, 3);
        Assert.Equal((false, null), (left.Chargers[DayCar].IsPluggedIn, left.Chargers[DayCar].GetChargeLevel(charger)));
    }

    [Fact]
    public void WhenBothCarsChargeOnOneCable_ThenTheySplitItUntilOneIsFull()
    {
        // Arrange
        var model = CreateModel(sharedCableCurrent: 16m, eveningArrival: new TimeOnly(9, 0));
        var state = model.Advance(model.Start(Midnight), Midnight.AddHours(8), isCloudy: false);
        var both = model.Advance(state, Midnight.AddHours(9), isCloudy: false);

        // Act
        var dayCarIsFull = both;
        while (dayCarIsFull.Chargers[DayCar].Car.RemainingEnergy > 0m)
        {
            dayCarIsFull = model.Advance(dayCarIsFull, dayCarIsFull.Time.AddMinutes(1), isCloudy: false);
        }

        // Assert
        Assert.Equal([5520m, 5520m], model.GetFlows(both, isCloudy: false).ChargingPowers.Values);
        Assert.Equal((0m, 11040m), (
            model.GetFlows(dayCarIsFull, isCloudy: false).ChargingPowers[DayCar],
            model.GetFlows(dayCarIsFull, isCloudy: false).ChargingPowers[EveningCar]));
    }

    [Fact]
    public void WhenACarWasPluggedInByHand_ThenItStaysWhenTheDailyCarWouldArrive()
    {
        // Arrange: an hour before the daily car, with a pause.
        var model = CreateModel();
        var state = model.Advance(model.Start(Midnight), Midnight.AddHours(8), isCloudy: false);
        var charger = state.Chargers[DayCar].PlugIn(state.Time, 30_000m, 11_040m) with { IsPaused = true };

        // Act
        var later = model.Advance(state with { Chargers = state.Chargers.SetItem(DayCar, charger) }, Midnight.AddHours(10), isCloudy: false);
        var evening = model.Advance(later, Midnight.AddHours(17), isCloudy: false);

        // Assert
        Assert.Equal(charger, later.Chargers[DayCar] with { LastReport = charger.LastReport });
        Assert.False(evening.Chargers[DayCar].IsPluggedIn);
    }

    [Theory]
    [InlineData("02:30", "07:00", 12_000)] // the car arrives in the hour that repeats
    [InlineData("02:00", "07:00", 12_000)]
    [InlineData("12:00", "02:30", 0)]      // the car leaves in it
    public void WhenTheClockGoesBack_ThenTheCarArrivesAndLeavesOnce(string arrival, string departure, int expectedEnergy)
    {
        // Arrange: at 03:00 it is 02:00 again.
        var midnight = new DateTimeOffset(2026, 10, 25, 0, 0, 0, TimeSpan.FromHours(2));
        var schedule = new CarSchedule(TimeOnly.Parse(arrival, CultureInfo.InvariantCulture), TimeOnly.Parse(departure, CultureInfo.InvariantCulture), 0);
        var model = CreateModel(daySchedule: schedule, timeZone: TimeZoneInfo.FindSystemTimeZoneById("Europe/Zurich"));
        var state = model.Start(midnight);

        // Act
        var morning = model.Advance(state, midnight.AddHours(7), isCloudy: false);

        // Assert
        Assert.Equal(expectedEnergy, morning.Chargers[DayCar].ChargedEnergy - state.Chargers[DayCar].ChargedEnergy, 3);
        Assert.Equal(expectedEnergy > 0, morning.Chargers[DayCar].IsPluggedIn);
    }

    private static HouseModel CreateModel(
        decimal cloudiness = 0.4m,
        decimal? sharedCableCurrent = null,
        TimeOnly? eveningArrival = null,
        CarSchedule? daySchedule = null,
        TimeZoneInfo? timeZone = null) => new(
        new HouseOptions(
            PeakPower: 10_000m,
            new BatteryOptions(10_000m, 0.1m, 5000m, 5000m, 0.9m),
            new WeatherPlan(Seed, cloudiness),
            new HouseholdPlan(Seed, 4),
            sharedCableCurrent,
            [
                new ChargerOptions(DayCar, 3, 16, 60_000m, 12_000m, daySchedule ?? new CarSchedule(new TimeOnly(9, 0), new TimeOnly(17, 0), 0), TimeSpan.FromMinutes(1)),
                new ChargerOptions(EveningCar, 3, 16, 60_000m, 15_000m, new CarSchedule(eveningArrival ?? new TimeOnly(18, 30), new TimeOnly(7, 0), 0), TimeSpan.FromMinutes(1))
            ]),
        timeZone ?? TimeZoneInfo.Utc);

    private static ImmutableArray<(HouseState State, HouseFlows Flows)> Run(HouseModel model, DateTimeOffset from, DateTimeOffset until)
    {
        var minutes = ImmutableArray.CreateBuilder<(HouseState, HouseFlows)>();
        for (var state = model.Start(from); state.Time < until; state = model.Advance(state, state.Time.AddMinutes(1), isCloudy: false))
        {
            minutes.Add((state, model.GetFlows(state, isCloudy: false)));
        }

        return minutes.ToImmutable();
    }
}
