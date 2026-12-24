using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Control;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Results;
using HomeBlaze.Energy.Simulation.Setup;
using HomeBlaze.Energy.Site;
using HomeBlaze.Energy.Tests.Testing;
using HomeBlaze.Energy.Tests.Testing.Control;
using HomeBlaze.Energy.Tests.Testing.Graph;
using static HomeBlaze.Energy.Tests.Testing.ResultDescription;

namespace HomeBlaze.Energy.Tests.Simulation.RealManager;

/// <summary>
/// Records a day on which the real control steers a car behind a slow cloud, and compares its results with what has really happened in the house. One kWh
/// costs 0.30 from the grid and earns 0.10 into it.
/// </summary>
public class ControlledDayTests
{
    private const double CarEnergy = 24_000d;

    [Theory]
    [InlineData(0, 24)]
    [InlineData(0, 12)]
    [InlineData(11, 24)]
    public async Task WhenTheRealControlSteersTheCar_ThenTheSavingIsThatOfTheRealHouse(int activeFrom, int activeTo)
    {
        // Arrange
        await using var house = new ControlledHouse();
        var day = new Day(house);

        // Act
        await day.RunAsync(activeFrom, activeTo);
        var results = await house.Host.SimulateAsync(house.Manager, house.Now.AddMinutes(-5));

        // Assert: a car that charges at once buys nearly everything. In the time without control, the real car does the same.
        var session = results.Sessions.Single();
        Assert.Equal(session.Real.Energy.Total, session.WithManager.Energy.Total, 1);
        Assert.Equal(CarEnergy, (double)session.Real.Energy.Total, 300d);
        Assert.InRange(session.ActiveShare, (activeTo - activeFrom) / 24m * 0.7m, 1m);
        Assert.Equal(day.CostWithoutManager, (double)results.WithoutManager.Cost, 0.15d);
        if (activeFrom == 0)
        {
            Assert.InRange((double)results.Saving, (day.CostWithoutManager - day.Cost) * 0.93d, (day.CostWithoutManager - day.Cost) * 1.07d);
        }

        // The simulation of what was real is close to the meters, whichever variant it was.
        Assert.InRange(ModelDeviation.Create(results).ImportedEnergy, -0.07m, 0.07m);
        Assert.InRange(ModelDeviation.Create(results).ExportedEnergy, -0.07m, 0.07m);
        Assert.Contains(results.DayProfiles[0].Real.Loads.Single().Periods, period => period.Reason == LoadReasonKind.WaitingForSurplus);
    }

    [Fact]
    public async Task WhenCopiesSimulateNextToTheActiveManager_ThenTheirResultsCanBeCompared()
    {
        // Arrange: one has the same settings, and the other one always charges at least slowly.
        await using var house = new ControlledHouse();
        var day = new Day(house);
        var same = AddCopy(house, "Same", _ => { });
        var other = AddCopy(house, "Other", load => load.WhenNoSurplus = WhenNoSurplus.Minimum);

        // Act
        await day.RunAsync(0, 24);
        var results = new List<SimulationComparison>();
        foreach (var manager in new[] { house.Manager, same, other })
        {
            (manager.Site, manager.SimulationStart) = (CreateSite(house), house.Manager.SimulationStart);
            results.Add(await house.Host.SimulateAsync(manager, house.Now.AddMinutes(-5)));
        }

        // Assert: what is real and what happens without a manager is the same for all of them.
        Assert.All(results, result => Assert.Equal(Describe(results[0].Real), Describe(result.Real)));
        Assert.All(results, result => Assert.Equal(Describe(results[0].WithoutManager), Describe(result.WithoutManager)));
        Assert.All(results, result => Assert.Equal(Describe(ModelDeviation.Create(results[0])), Describe(ModelDeviation.Create(result))));
        Assert.Equal([0m, 1m, 1m], results.Select(result => decimal.Round(result.Sessions.Single().OtherActiveShare, 1)));

        // The copy with the same settings charges with the sun as the active one did, and the other one also from the grid in the morning.
        Assert.InRange(results[1].Saving, results[0].Saving * 0.93m, results[0].Saving * 1.07m);
        Assert.InRange(results[2].Saving, 0m, results[0].Saving - 0.2m);
    }

    [Fact]
    public async Task WhenTheActiveManagerLeavesTheCarAloneWithoutAMeter_ThenThereIsNoSaving()
    {
        // Arrange: the car takes 7.36 kW, and the charger could give 11.04 kW. The meter of the control is gone, but the history has another one.
        await using var house = new ControlledHouse { IsGridReachable = false };
        house.Host.Add("Sun", new TestMeter());
        house.Manager.Site = CreateSite(house);
        house.Manager.SimulationStart = DateOnly.FromDateTime(house.Now.UtcDateTime);
        house.Charger.Situation = house.Charger.Situation with { IsPluggedIn = false, MaximumCarPower = 7360m };
        house.Charger.Poll();
        using var recording = house.Host.RecordChanges();
        RecordedControl.Record(house.Manager);
        house.Load.RecordMode();
        house.Stepped = () =>
        {
            house.Host.House.Now = house.Now;
            house.Host.House
                .Record("/Grid/Meter/Power", house.Now, 500m + house.Charger.Situation.Power - 6000m)
                .Record("/Sun/Power", house.Now, 6000m)
                .Record("/Car/ChargingPower", house.Now, house.Charger.ChargingPower)
                .RecordPluggedIn("/Car/IsPluggedIn", house.Now, house.Charger.IsPluggedIn);
        };

        // Act
        await house.RunAsync(30);
        house.Charger.Situation = house.Charger.Situation with { IsPluggedIn = true };
        await house.RunAsync(180);
        house.Charger.Situation = house.Charger.Situation with { IsPluggedIn = false };
        await house.RunAsync(30);
        var results = await house.Host.SimulateAsync(house.Manager, house.Now.AddMinutes(-5));

        // Assert
        Assert.Equal(ControlState.DataMissing, house.Manager.Control);
        var session = results.Sessions.Single();
        Assert.Equal((1m, 22_080d), (session.ActiveShare, (double)session.Real.Energy.Total), (expected, actual) =>
            expected.Item1 == actual.Item1 && Math.Abs(expected.Item2 - actual.Item2) < 1000d);
        Assert.InRange(results.Saving, -0.05m, 0.05m);
    }

    private static EnergyManager AddCopy(ControlledHouse house, string name, Action<ChargerLoad> change)
    {
        var manager = house.AddManager(name);
        var load = new ChargerLoad { ChargerPath = "/Car", ReportingDelay = TimeSpan.FromMinutes(3) };
        change(load);
        manager.Loads = new Dictionary<string, FlexibleLoadAdapter> { ["Car"] = load };
        return manager;
    }

    private static EnergySite CreateSite(ControlledHouse house) => new()
    {
        GridMeters = [new PowerMeterReference { Path = house.Manager.Site.GridMeters[0].Path }],
        ProductionMeters = [new PowerMeterReference { Path = "/Sun/Power" }]
    };

    /// <summary>A sunny day with clouds from 12:00 to 14:00. A car that takes up to 11.04 kW is there from 07:00 to 19:00.</summary>
    private sealed class Day(ControlledHouse house)
    {
        private readonly TestMeter _sun = new();
        private double _charged;
        private double _chargedAtOnce;

        public double Cost { get; private set; }

        public double CostWithoutManager { get; private set; }

        public async Task RunAsync(int activeFrom, int activeTo)
        {
            house.Host.Add("Sun", _sun);
            house.Manager.Site = CreateSite(house);
            house.Manager.SimulationStart = DateOnly.FromDateTime(house.Now.UtcDateTime);
            house.Load.ReportingDelay = TimeSpan.FromMinutes(3);
            house.Manager.IsEnabled = false;
            house.Charger.Situation = house.Charger.Situation with { IsPluggedIn = false };
            house.Charger.Poll();
            using var recording = house.Host.RecordChanges();
            RecordedControl.Record(house.Manager);
            house.Load.RecordMode();
            house.Stepped = Follow;
            for (var start = house.Now; house.Now < start.AddHours(24.2);)
            {
                var hour = (house.Now - start).TotalHours;
                house.Manager.IsEnabled = hour >= activeFrom && hour < activeTo;
                house.Production = (decimal)GetSun(hour);
                house.Charger.Situation = house.Charger.Situation with { IsPluggedIn = hour is >= 7 and < 19, WantsPower = _charged < CarEnergy };
                await house.StepAsync();
            }
        }

        private static double GetSun(double hour)
        {
            var sun = Math.Max(0d, 9000d * Math.Sin((hour - 6d) / 14d * Math.PI));
            return hour is >= 12 and < 14 && (int)(hour * 12d) % 3 == 0 ? sun * 0.25d : sun;
        }

        // The meters at once, and the charger as its cloud shows it.
        private void Follow()
        {
            house.Host.House.Now = house.Now;
            var (grid, sun) = ((double)house.Grid.Meter.Power!.Value, (double)house.Production);
            house.Host.House
                .Record("/Grid/Meter/Power", house.Now, (decimal)grid)
                .Record("/Sun/Power", house.Now, (decimal)sun)
                .Record("/Car/ChargingPower", house.Now, house.Charger.ChargingPower)
                .RecordPluggedIn("/Car/IsPluggedIn", house.Now, house.Charger.IsPluggedIn);
            var power = (double)house.Charger.Situation.Power;
            var powerAtOnce = house.Charger.Situation.IsPluggedIn && _chargedAtOnce < CarEnergy ? 11_040d : 0d;
            _charged += power / 120d;
            _chargedAtOnce += powerAtOnce / 120d;
            Cost += GetCost(grid);
            CostWithoutManager += GetCost(grid - power + powerAtOnce);
        }

        private static double GetCost(double gridPower) => gridPower / 120_000d * (gridPower > 0d ? 0.3d : 0.1d);
    }
}
