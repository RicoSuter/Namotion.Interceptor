using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Simulation;
using HomeBlaze.Energy.Simulation.Recording;
using HomeBlaze.Energy.Simulation.Recording.Sources;
using HomeBlaze.Energy.Tests.Testing;
using HomeBlaze.Energy.Tests.Testing.Graph;
using static HomeBlaze.Energy.Tests.Testing.ResultDescription;

namespace HomeBlaze.Energy.Tests.Simulation.RealManager;

/// <summary>A manager that simulates while another one with the same charger is active, or was active before.</summary>
public class OtherManagerTests
{
    [Fact]
    public void WhenAnotherManagerSteeredTheCar_ThenOnlyTheHouseWithThisManagerIsDifferent()
    {
        // Arrange: the active manager lets the car charge from 11:00 on with 6.9 kW. The simulated one starts it at 10:05:30.
        var active = CreateControlledDay().SetControlling(0, 24).Run().Results;

        // Act
        var copy = CreateControlledDay().SetControlling(0, 24, isControlling: false).SetSteeredByOther(1, 0, 24).Run().Results;

        // Assert
        Assert.Equal(Describe(active.WithoutManager), Describe(copy.WithoutManager));
        Assert.Equal(Describe(ModelDeviation.Create(active)), Describe(ModelDeviation.Create(copy)));
        Assert.Equal(Describe(active.Days.Single().Reference), Describe(copy.Days.Single().Reference));
        Assert.Equal(Describe(active.DayProfiles.Single().Real), Describe(copy.DayProfiles.Single().Real));
        Assert.Equal(4.416m, copy.Saving, 9);

        var session = copy.Sessions.Single();
        Assert.Equal(new DateTimeOffset(2026, 6, 15, 10, 5, 30, TimeSpan.Zero), session.WithManager.StartedAt);
        Assert.Equal((0m, 1m, 0m, 1m), (session.ActiveShare, session.OtherActiveShare, copy.Days.Single().ActiveShare, copy.Days.Single().OtherActiveShare));
        Assert.Equal((1m, 0m), (active.Days.Single().ActiveShare, active.Days.Single().OtherActiveShare));
        Assert.Empty(copy.ActivePeriods);
        Assert.Contains(copy.DayProfiles.Single().WithManager.Loads.Single().Periods, period => period is { Reason: LoadReasonKind.OnSurplus, IsCharging: true });
    }

    [Fact]
    public void WhenTheOtherManagerOnlySteeredOneCharger_ThenTheOtherChargerIsAsBefore()
    {
        // Arrange: both cars are paused since 12:00, the first one by the other manager.
        var house = new ConstructedHouse(14, chargerCount: 2).SetBaseLoad(0, 14, 500);
        foreach (var number in new[] { 1, 2 })
        {
            house.SetChargingPower(number, 11, 12, 6900).AddSession(number, 8, null, 6900m, 6900m);
        }

        house.SetSteeredByOther(1, 0, 14).SetSteeredByOther(2, 0, 14, isSteered: false).SetRequest(1, 12, 14, 0, LoadReasonKind.WaitingForSurplus);

        // Act
        var sessions = house.Run().Results.Sessions;

        // Assert: only the second one is full.
        Assert.Equal([10000m, 6900m], sessions.Select(session => session.WithoutManager.Energy.Total + session.WithoutManager.MissingEnergy));
        Assert.Equal([1m, 0m], sessions.Select(session => session.OtherActiveShare));
    }

    [Fact]
    public void WhenTheOtherManagerTakesOver_ThenEachOneIsActiveInItsTime()
    {
        // Arrange: the own control is not known anymore when the other one begins at 12:00, and the other one not after 18:00.
        var house = CreateControlledDay().SetControlling(0, 12).SetSteeredByOther(1, 0, 12, isSteered: false).SetSteeredByOther(1, 12, 18);

        // Act
        var results = house.Run().Results;

        // Assert
        Assert.Equal((0.5m, 0.5m), (results.Days.Single().ActiveShare, results.Days.Single().OtherActiveShare));
        Assert.Equal(house.At(12), results.ActivePeriods.Single().To);
    }

    [Fact]
    public async Task WhenSeveralManagersHaveTheCharger_ThenTheOneThatWasActiveCounts()
    {
        // Arrange: the first one controls from 08:00 to 10:00, the second one from 10:00 on, and both requests are always recorded.
        var start = RandomDays.Start;
        var house = new RecordedHouse(start.AddHours(-1), start.AddHours(14)).Record("/Grid", start, 500m).Record("/Car/Power", start, 0m)
            .RecordPluggedIn("/Car/IsPluggedIn", start, true).RecordPluggedIn("/IsControlling", start, false)
            .RecordPluggedIn("/First/IsControlling", start, false).RecordPluggedIn("/Second/IsControlling", start, false)
            .RecordPluggedIn("/First/IsControlling", start.AddHours(8), true).RecordPluggedIn("/First/IsControlling", start.AddHours(10), false)
            .RecordPluggedIn("/Second/IsControlling", start.AddHours(10), true)
            .Record("/First/Request", start, 4140m).Record("/Second/Request", start, 6900m)
            .RecordName<LoadReasonKind>("/First/Reason", start, LoadReasonKind.OnSurplus).RecordName<LoadReasonKind>("/Second/Reason", start, LoadReasonKind.OnBattery);
        var charger = new RecordedCharger("Car", "/Car/Power", "/Car/IsPluggedIn", TimeSpan.FromMinutes(2));
        var sources = new RecordedSources([new("/Grid", false)], [], false, [], [charger])
        {
            IsControllingPath = "/IsControlling",
            OtherManagers =
            [
                new("Car", "/First/IsControlling", "/First/Request", "/First/Reason", "/First/Control"),
                new("Car", "/Second/IsControlling", "/Second/Request", "/Second/Reason", "/Second/Control"),
                new("Car", "/Deleted/IsControlling", "/Deleted/Request", "/Deleted/Reason", "/Deleted/Control")
            ]
        };

        // Act
        var timeline = await house.ReadAsync(sources, start, start.AddHours(13));

        // Assert
        Assert.Equal((false, null, null), Get(timeline, 7));
        Assert.Equal((true, 4140m, LoadReasonKind.OnSurplus), Get(timeline, 9));
        Assert.Equal((true, 6900m, LoadReasonKind.OnBattery), Get(timeline, 11));

        static (bool?, decimal?, LoadReasonKind?) Get(HouseTimeline timeline, int hour) =>
            (timeline.IsSteeredByOther(0, hour * 120), timeline.GetRequestedPower(0, hour * 120), timeline.GetReason(0, hour * 120));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhenTheSimulationContinuesWhileTheControlIsNotKnown_ThenTheLastKnownOneStillGoesOn(bool isOther)
    {
        // Arrange: known from 01:00 to 02:00, and the simulation continues at 03:00.
        var start = RandomDays.Start;
        var path = isOther ? "/Other/IsControlling" : "/IsControlling";
        var house = new RecordedHouse(start.AddHours(-1), start.AddHours(6)).Record("/Grid", start, 500m).Record("/Car/Power", start, 0m)
            .RecordPluggedIn("/Car/IsPluggedIn", start, false).RecordPluggedIn(path, start.AddHours(1), true).RecordPluggedIn(path, start.AddHours(2), null);
        var charger = new RecordedCharger("Car", "/Car/Power", "/Car/IsPluggedIn", TimeSpan.Zero);
        var sources = new RecordedSources([new("/Grid", false)], [], false, [], [charger])
        {
            IsControllingPath = "/IsControlling",
            OtherManagers = [new("Car", "/Other/IsControlling", null, null, null)]
        };
        var engine = new SimulationEngine(new ConstructedHouse(1).Options with { Loads = [SimulatedLoad.Create(charger, phases: 3, maximumCurrent: 16m, voltage: 230m)] });

        // Act
        var first = engine.Run(engine.Start(start), await house.ReadAsync(sources, start, start.AddHours(3)));
        var second = engine.Run(first.Checkpoint, await house.ReadAsync(sources, first.Checkpoint.Time, start.AddHours(5)));

        // Assert
        Assert.Equal(start.AddHours(3), first.Checkpoint.Time);
        var day = second.Results.Days.Single();
        Assert.Equal(isOther ? (0m, 0.8m) : (0.8m, 0m), (day.ActiveShare, day.OtherActiveShare));
    }

    [Fact]
    public async Task WhenAnotherManagerOfTheGraphHasTheSameCharger_ThenItIsFoundUntilItIsDeleted()
    {
        // Arrange: it calls the charger differently and leads to it from itself. Two more have another charger or none.
        await using var host = new EnergyTestHost();
        host.Add("Another", new TestCharger());
        var manager = AddManager(host, "Energy", "Car", "/Charger");
        AddManager(host, "First", "Garage", "/Charger");
        AddManager(host, "Second", "Car", "/Another");
        AddManager(host, "Third", "Car", "/Gone");

        // Act
        var setup = host.CreateSetup(manager);
        var sameSetup = host.CreateSetup(manager);

        // Assert
        var other = Assert.Single(setup.Sources.OtherManagers);
        Assert.Equal(("Car", "/First/IsControlling"), (other.LoadId, other.IsControllingPath));
        Assert.EndsWith("RequestedPower", other.RequestedPowerPath, StringComparison.Ordinal);
        Assert.Contains("Garage", other.RequestedPowerPath, StringComparison.Ordinal);
        Assert.EndsWith("ControlReason", other.ReasonPath, StringComparison.Ordinal);
        Assert.EndsWith("RecordedControl", other.StatePath, StringComparison.Ordinal);
        Assert.True(setup.IsSameAs(sameSetup));

        // Act
        host.Root.Children = host.Root.Children.Where(child => child.Key != "First").ToDictionary();

        // Assert: the simulation begins again.
        Assert.Empty(host.CreateSetup(manager).Sources.OtherManagers);
        Assert.False(setup.IsSameAs(host.CreateSetup(manager)));
    }

    [Fact]
    public async Task WhenTheOtherManagerWasActiveInThePast_ThenTheResultsKnowIt()
    {
        // Arrange: it controlled yesterday until noon and is switched off now.
        await using var host = new EnergyTestHost();
        var manager = AddManager(host, "Energy", "Car", "/Charger");
        AddManager(host, "Other", "Car", "/Charger");
        host.House.RecordPluggedIn("/Other/IsControlling", host.Now.AddDays(-1), true).RecordPluggedIn("/Other/IsControlling", host.Now.AddHours(-12), false);

        // Act
        var results = await host.SimulateAsync(manager, host.Now.AddMinutes(-4));

        // Assert
        Assert.Equal([0m, 0.5m], results.Days.Select(day => decimal.Round(day.OtherActiveShare, 2)));
        Assert.All(results.Days, day => Assert.Equal(0m, day.ActiveShare));
    }

    private static EnergyManager AddManager(EnergyTestHost host, string name, string loadName, string chargerPath)
    {
        var manager = host.CreateManager();
        manager.Loads = new Dictionary<string, FlexibleLoadAdapter> { [loadName] = new ChargerLoad { ChargerPath = chargerPath, Mode = FlexibleLoadMode.Optimize } };
        host.Add(name, manager);
        return manager;
    }

    private static ConstructedHouse CreateControlledDay() => new ConstructedHouse(24).SetBaseLoad(0, 24, 500).SetPv(10, 16, 8000)
        .AddSession(1, 8, 20, 22080m, 6900m).ChangeSession(session => session with { IsMaximumPowerKnown = false })
        .SetChargingPower(1, 11, 14.2, 6900).SetRequest(1, 8, 11, 0, LoadReasonKind.WaitingForSurplus).SetRequest(1, 11, 20, 6900, LoadReasonKind.OnSurplus);
}
