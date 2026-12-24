using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Loads.Vehicles;
using HomeBlaze.Energy.Results;
using HomeBlaze.Energy.Results.Profiles;
using HomeBlaze.Energy.Simulation;
using HomeBlaze.Energy.Simulation.House;
using HomeBlaze.Energy.Simulation.Recording;
using HomeBlaze.Energy.Simulation.Recording.Sources;
using HomeBlaze.Energy.Simulation.Vehicles;
using HomeBlaze.Energy.Site;
using HomeBlaze.Energy.Surplus;
using HomeBlaze.Energy.Tariffs;
using HomeBlaze.Energy.Tests.Testing;
using static HomeBlaze.Energy.Tests.Testing.ResultDescription;

namespace HomeBlaze.Energy.Tests.Simulation;

/// <summary>
/// The results must not depend on how often a running simulation continues, and decisions not on what happens after them.
/// </summary>
public class SimulationCutTests
{
    private static readonly DateTimeOffset Start = RandomDays.Start;

    [Theory]
    [InlineData(1, 1)]
    [InlineData(3, 1)]
    [InlineData(4, 60)]
    public async Task WhenASimulationFollowsTheRecording_ThenItsResultsAreAlwaysThoseOfASingleRun(int seed, int meterMinutes)
    {
        // Arrange
        var random = new Random(seed);
        var house = RandomDays.Record(random, TimeSpan.FromMinutes(meterMinutes));

        // Act & Assert
        await AssertPiecesAreASingleRunAsync(random, house, RandomDays.Sources, new SimulationEngine(CreateOptions()));
    }

    [Theory]
    [InlineData(11, 1)]
    [InlineData(14, 60)]
    [InlineData(2035, 1)] // a reading within the minutes after which an unplugging is known
    public async Task WhenTheCarsReportTheirLevel_ThenTheResultsAreAlsoThoseOfASingleRun(int seed, int meterMinutes)
    {
        // Arrange
        var random = new Random(seed);
        var house = RandomDays.Record(random, TimeSpan.FromMinutes(meterMinutes));
        RandomDays.RecordVehicles(random, house);

        // Act & Assert
        var results = await AssertPiecesAreASingleRunAsync(
            random, house, RandomDays.SourcesWithVehicles, new SimulationEngine(CreateOptionsWithVehicles()));
        Assert.InRange(results.KnownLevelShare!.Value, 0.2m, 0.9m);
        Assert.Contains(results.Sessions, session => session.Vehicle!.Name is null);
        Assert.Contains(results.DayProfiles.SelectMany(day => day.WithManager.Loads).SelectMany(load => load.Periods), period => period.Reason == LoadReasonKind.BelowMinimumLevel);
    }

    [Theory]
    [InlineData(21, 1)]
    [InlineData(24, 60)]
    public async Task WhenTheManagerIsSwitchedOnAndOff_ThenTheResultsAreAlsoThoseOfASingleRun(int seed, int meterMinutes)
    {
        // Arrange
        var random = new Random(seed);
        var house = RandomDays.Record(random, TimeSpan.FromMinutes(meterMinutes));
        RandomDays.RecordControl(random, house);

        // Act & Assert
        var results = await AssertPiecesAreASingleRunAsync(random, house, RandomDays.SourcesWithControl, new SimulationEngine(CreateOptions()));
        Assert.True(results.ActivePeriods.Length > 2);
        Assert.Contains(results.Sessions, session => session.ActiveShare is > 0m and < 1m);
        Assert.Contains(results.Sessions, session => session.OtherActiveShare is > 0m and < 1m);
        Assert.All(results.Days, day => Assert.InRange(day.ActiveShare + day.OtherActiveShare, 0m, 1m));
        Assert.Contains(results.DayProfiles, profile => profile.Real.Loads.Sum(load => load.Periods.Count(period => period.Reason is not null)) > 10);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(60)]
    [InlineData(90)]
    public async Task WhenTheChargingEndedBeforeThePlugInWasReported_ThenPiecesGiveTheResultOfASingleRun(int secondsBeforePlugIn)
    {
        // Arrange: 6 kW for 30 s, then the car stays plugged in without charging.
        var charger = RandomDays.Sources.Chargers[0];
        var sources = new RecordedSources([new("/Grid", false)], [], false, [], [charger]);
        var options = CreateOptions();
        var engine = new SimulationEngine(new SimulationOptions(
            options.Site, Battery: null, [options.Loads[0]], options.Circuits, options.Tariff, options.TimeZone));

        var pluggedInAt = Start.AddHours(1);
        var endedAt = pluggedInAt.AddSeconds(-secondsBeforePlugIn);
        var house = new RecordedHouse(Start.AddHours(-1), Start.AddHours(4))
            .Record("/Grid", Start.AddMinutes(-30), 500m)
            .Record(charger.ChargingPowerPath, Start.AddMinutes(-30), 0m)
            .RecordPluggedIn(charger.IsPluggedInPath, Start.AddMinutes(-30), false)
            .Record(charger.ChargingPowerPath, endedAt.AddSeconds(-30), 6000m)
            .Record(charger.ChargingPowerPath, endedAt, 0m)
            .RecordPluggedIn(charger.IsPluggedInPath, pluggedInAt, true);
        var state = engine.Start(Start);

        // Act & Assert: it is full after half an hour.
        foreach (var minutes in new[] { 70, 89, 90, 91, 180 })
        {
            var end = Start.AddMinutes(minutes);
            var update = engine.Run(state, await house.ReadAsync(sources, state.Time, end));
            var single = engine.Run(engine.Start(Start), await house.ReadAsync(sources, Start, end));
            state = update.Checkpoint;

            Assert.Equal(Describe(single.Results), Describe(update.Results));
            Assert.Equal(pluggedInAt, state.Time);
            var session = update.Results.Sessions.Single().WithoutManager;
            Assert.Equal(minutes < 90 ? 10000m : 50m, session.Energy.Total + session.MissingEnergy, 6);
        }
    }

    [Theory]
    [InlineData(1, 1, false)]
    [InlineData(2, 1, false)]
    [InlineData(3, 60, false)]
    [InlineData(4, 60, false)]
    [InlineData(1, 1, true)]
    [InlineData(2, 1, true)]
    [InlineData(3, 60, true)]
    [InlineData(4, 60, true)]
    public async Task WhenDaysAreSimulated_ThenTheirPartsAddUp(int seed, int meterMinutes, bool isSwitched)
    {
        // Arrange
        var random = new Random(seed);
        var house = RandomDays.Record(random, TimeSpan.FromMinutes(meterMinutes));
        if (isSwitched)
        {
            RandomDays.RecordControl(random, house);
        }

        var engine = new SimulationEngine(CreateOptions());
        var timeline = await house.ReadAsync(isSwitched ? RandomDays.SourcesWithControl : RandomDays.Sources, Start, At(RandomDays.StepCount));

        // Act
        var results = engine.Run(engine.Start(Start), timeline).Results;

        // Assert: a session gets exactly the energy that the recording assigns to it, also what was reported before or after it.
        Assert.True(results.Sessions.Length > 10);
        foreach (var (session, recorded) in results.Sessions.Zip(timeline.Sessions))
        {
            Assert.Equal((recorded.LoadId, recorded.PluggedInAt), (session.LoadId, session.PluggedInAt));
            Assert.Equal(recorded.Energy, session.Real.Energy.Total, 9);
            Assert.Equal((recorded.ChargingStartedAt, recorded.ChargingEndedAt), (session.Real.StartedAt, session.Real.EndedAt));

            // What a car wants that is still plugged in is an assumption, but the same in both houses.
            var wanted = session.WithoutManager.Energy.Total + session.WithoutManager.MissingEnergy;
            Assert.Equal(wanted, session.WithManager.Energy.Total + session.WithManager.MissingEnergy, 5);
            Assert.True(session.IsPreliminary || Math.Abs(recorded.Energy - wanted) < 0.00001m);
        }

        foreach (var (totals, select) in new (EnergyTotals, Func<SessionResult, SessionCharging>)[]
        {
            (results.Real, session => session.Real),
            (results.WithoutManager, session => session.WithoutManager),
            (results.WithManager, session => session.WithManager)
        })
        {
            for (var index = 0; index < totals.Loads.Length; index++)
            {
                var load = totals.Loads[index];
                var sessions = results.Sessions.Where(session => session.LoadId == load.LoadId).Select(select).ToArray();
                Assert.Equal(sessions.Sum(session => session.Energy.FromPv), load.Energy.FromPv, 9);
                Assert.Equal(sessions.Sum(session => session.Energy.FromBattery), load.Energy.FromBattery, 9);
                Assert.Equal(sessions.Sum(session => session.Energy.FromGrid), load.Energy.FromGrid, 9);
                Assert.Equal(sessions.Sum(session => session.MissingEnergy), load.MissingEnergy, 9);
            }
        }

        Assert.Equal(timeline.GetNegativeEnergy().BaseLoad, results.NegativeConsumption * GetConsumption(results.Real, timeline.Count), 6);
        Assert.True(meterMinutes == 1 || results.WithManager.Loads.Sum(load => load.Energy.Total) > 10000m);

        decimal GetConsumption(EnergyTotals real, int count) => Enumerable.Range(0, count)
            .Sum(index => timeline.TryGetStep(index, out var step) ? step.BaseLoad / 120m : 0m) + real.Loads.Sum(load => load.Energy.Total);
    }

    [Fact]
    public void WhenLaterInputChanges_ThenTheDaysBeforeStayTheSame()
    {
        // Arrange: a car that stays over midnight and is not full before it, whatever it wants in the end.
        var results = CreateHouse(secondDayPv: 8000, energy: 60000m).Run().Results;
        var changed = CreateHouse(secondDayPv: 100, energy: 90000m).Run().Results;

        // Act
        var (before, after) = (results.Days[0].WithManager, changed.Days[0].WithManager);

        // Assert
        Assert.Equal(Describe(before), Describe(after));
        Assert.True(before.Loads.Single().Energy.Total > 10000m);
        Assert.NotEqual(Describe(results.Days[1].WithManager), Describe(changed.Days[1].WithManager));
    }

    [Theory]
    [InlineData(34)]
    [InlineData(178)]
    [InlineData(208)]
    [InlineData(234)]
    [InlineData(288)]
    public async Task WhenTheCarsReportOtherLevelsLater_ThenTheManagerDecidesTheSameBefore(int seed)
    {
        // Arrange
        var changedFrom = At(new Random(seed).Next(500, 3000));

        // Act
        var expected = await SimulateAsync(null);
        var actual = await SimulateAsync(changedFrom);

        // Assert: no car from before is still plugged in at the end, because then what it wants depends on its level.
        Assert.DoesNotContain(expected.Sessions, session => session.IsPreliminary && session.PluggedInAt <= changedFrom);
        Assert.Equal(GetPowers(expected), GetPowers(actual));
        Assert.NotEqual(Describe(expected.WithManager), Describe(actual.WithManager));

        async Task<SimulationComparison> SimulateAsync(DateTimeOffset? time)
        {
            var random = new Random(seed);
            var house = RandomDays.Record(random, TimeSpan.FromMinutes(60));
            RandomDays.RecordVehicles(random, house, time);
            var engine = new SimulationEngine(CreateOptionsWithVehicles());
            return engine.Run(engine.Start(Start), await house.ReadAsync(RandomDays.SourcesWithVehicles, Start, At(RandomDays.StepCount))).Results;
        }

        float[] GetPowers(SimulationComparison results) =>
        [
            .. results.DayProfiles.SelectMany(day => day.WithManager.Loads.SelectMany(
                load => load.Power.Where((_, index) => day.Start + (index + 1) * DayProfile.Interval <= changedFrom)))
        ];
    }

    [Fact]
    public void WhenTheCarIsStillPluggedIn_ThenWhatItLacksOnlyCountsUntilItGetsIt()
    {
        // Arrange: no sun on the first day, enough on the second one.
        var firstDay = new ConstructedHouse(24).AddSession(1, 7, null, 20000m);
        var bothDays = CreateHouse(secondDayPv: 8000, energy: 20000m, firstDayPv: 0);

        // Act
        var first = firstDay.Run();
        var both = bothDays.Run();

        // Assert
        Assert.Equal((20000m, 20000m), (first.Results.WithManager.MissingEnergy, first.Results.Sessions.Single().WithManager.MissingEnergy));
        Assert.Equal((0m, 0m), (both.Results.WithManager.MissingEnergy, both.Results.Sessions.Single().WithManager.MissingEnergy));
        Assert.Equal(Start.AddHours(7), first.Checkpoint.Time);
    }

    private static async Task<SimulationComparison> AssertPiecesAreASingleRunAsync(
        Random random, RecordedHouse house, RecordedSources sources, SimulationEngine engine)
    {
        var reader = new TimelineReader(() => [house.Store]);
        var state = engine.Start(Start);
        var repeatedSteps = 0;
        SimulationComparison? results = null;

        // As it runs, the recording reaches only to the longest reporting delay after the end, and the reader keeps what it knows.
        for (var step = 0; step < RandomDays.StepCount;)
        {
            step = Math.Min(RandomDays.StepCount, step + random.Next(1, 400));
            house.Now = At(step).AddMinutes(2);
            var timeline = await reader.ReadAsync(sources, state.Time, At(step), RecordedHouse.Step, CancellationToken.None);
            var update = engine.Run(state, timeline);
            var repeated = engine.Run(state, timeline);
            var single = engine.Run(engine.Start(Start), await house.ReadAsync(sources, Start, At(step)));

            Assert.Equal(Describe(single.Results), Describe(update.Results));
            Assert.Equal(Describe(single.Results), Describe(repeated.Results));
            Assert.Equal(single.Checkpoint.Time, update.Checkpoint.Time);
            repeatedSteps += (int)((At(step) - update.Checkpoint.Time) / RecordedHouse.Step);
            (state, results) = (update.Checkpoint, update.Results);
        }

        Assert.True(repeatedSteps > 100);
        return results!;
    }

    private static ConstructedHouse CreateHouse(double secondDayPv, decimal energy, double firstDayPv = 8000) => new ConstructedHouse(48)
        .SetBaseLoad(0, 48, 500).SetPv(10, 16, firstDayPv).SetPv(34, 40, secondDayPv).AddSession(1, 7, null, energy);

    private static SimulationOptions CreateOptions()
    {
        var circuit = new CircuitInput("Chargers", Parent: null, MaximumPower: null, MaximumCurrent: 16m, IsEnforcedByDevices: true, UnmanagedPower: 0m);
        var night = new TariffWindow(TariffDays.Weekday, new TimeOnly(20, 0), new TimeOnly(7, 0), 0.2m, 0.05m);
        return new SimulationOptions(
            new SiteOptions { ResidualPower = 0m },
            new BatteryOptions(10000m, 0.1m, 5000m, 5000m, 0.9m),
            [.. RandomDays.Sources.Chargers.Select((charger, index) =>
                SimulatedLoad.Create(charger, phases: index == 0 ? 3 : 1, maximumCurrent: 16m, EnergySite.DefaultVoltage) with { Circuit = circuit.Name, Priority = index + 1 })],
            [circuit],
            ConstructedHouse.CreateTariff(0.3m, 0.1m, night),
            TimeZoneInfo.FindSystemTimeZoneById("Europe/Zurich"));
    }

    private static SimulationOptions CreateOptionsWithVehicles()
    {
        var options = CreateOptions();
        return options with
        {
            Loads =
            [
                .. options.Loads.Select(load => load with
                {
                    Vehicles = new SimulatedVehicles(
                        [
                            .. RandomDays.SourcesWithVehicles.Vehicles
                                .Where(vehicle => vehicle.LoadId == load.Charger.Id)
                                .Select(vehicle => new SimulatedVehicle(vehicle, vehicle.Name == "Small" ? 20_000m : 70_000m, 0.9m, 0.4m))
                        ],
                        load.Priority == 1 ? WhenUnknown.SurplusOnly : WhenUnknown.Fast)
                })
            ]
        };
    }

    private static DateTimeOffset At(int step) => Start + step * RecordedHouse.Step;
}
