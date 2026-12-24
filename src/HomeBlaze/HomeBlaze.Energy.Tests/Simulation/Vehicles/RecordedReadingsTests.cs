using HomeBlaze.Energy.Loads.Vehicles;
using HomeBlaze.Energy.Results;
using HomeBlaze.Energy.Simulation;
using HomeBlaze.Energy.Simulation.Recording.Sources;
using HomeBlaze.Energy.Simulation.Vehicles;
using HomeBlaze.Energy.Site;
using HomeBlaze.Energy.Surplus;
using HomeBlaze.Energy.Tests.Testing;

namespace HomeBlaze.Energy.Tests.Simulation.Vehicles;

/// <summary>
/// A car of 60 kWh that is plugged in from 18:00 to 08:00 of the next day, with everything read from the history. There is no sun, so it only charges
/// with the manager while it is below its minimum level of 30 %. 10 points are 6666.7 Wh from the charger, about 36 min at full power.
/// </summary>
public class RecordedReadingsTests
{
    private static readonly DateTimeOffset Start = new(2026, 6, 15, 0, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(25.5)]
    [InlineData(34)]
    public async Task WhenTheCarReportsALowerLevelHoursLater_ThenTheManagerDoesNotActOnItBefore(double until)
    {
        // Arrange: 35 % at 18:05 and 25 % at 01:00, before the real charging from 02:00 on.
        var house = CreateHouse(chargingFrom: 26, chargingTo: 28).Record("/Car/Level", At(18 + 5 / 60d), 0.35m).Record("/Car/Level", At(25), 0.25m);

        // Act
        var results = await SimulateAsync(house, until);

        // Assert
        Assert.Equal(At(25), results.Sessions.Single().WithManager.StartedAt);
        Assert.Equal(0.35m, results.Sessions.Single().Vehicle!.LevelAtPlugIn);
    }

    [Fact]
    public async Task WhenTheCarComesHomeEmptierThanItsLastReading_ThenItsFirstReadingAfterThePlugInShowsIt()
    {
        // Arrange: 56 % before the drive, and it charges at once when it comes home. After 10 min with 11.04 kW, or 2.76 points, it reports 29.76 %.
        var house = CreateHouse(chargingFrom: 18, chargingTo: 20).Record("/Car/Level", At(15), 0.56m).Record("/Car/Level", At(18 + 10 / 60d), 0.2976m);

        // Act
        var results = await SimulateAsync(house, 34);

        // Assert: the simulated car has not charged yet, so it reports the 27 % that it came with.
        var session = results.Sessions.Single();
        Assert.Equal(0.27m, session.Vehicle!.LevelAtPlugIn!.Value, 6);
        Assert.Equal(At(18 + 10 / 60d), session.WithManager.StartedAt);
        Assert.InRange(session.WithManager.Level!.Value, 0.305m, 0.315m);
        Assert.Equal(0.27m + 0.3312m, session.Real.Level!.Value, 6);
    }

    [Theory]
    [InlineData(0.13, 0)] // 3.6 points below 0, which the size of the battery can explain
    [InlineData(0.1, null)]
    public async Task WhenTheFirstReadingIsBelowWhatWasCharged_ThenTheLevelIsUnknown(double level, int? expectedLevel)
    {
        // Arrange: 11.04 kWh, or 16.56 points, until then.
        var house = CreateHouse(chargingFrom: 18, chargingTo: 20).Record("/Car/Level", At(19), (decimal)level);

        // Act
        var results = await SimulateAsync(house, 34);

        // Assert
        Assert.Equal(expectedLevel, results.Sessions.Single().Vehicle!.LevelAtPlugIn);
    }

    [Fact]
    public async Task WhenAReadingIsNoShare_ThenTheOneBeforeItStillCounts()
    {
        // Arrange
        var house = CreateHouse(chargingFrom: 26, chargingTo: 28).Record("/Car/Level", At(16), 0.2m).Record("/Car/Level", At(17), 20m);

        // Act
        var results = await SimulateAsync(house, 34);

        // Assert
        Assert.Equal((0.2m, At(18)), (results.Sessions.Single().Vehicle!.LevelAtPlugIn, results.Sessions.Single().WithManager.StartedAt));
    }

    [Theory]
    [InlineData(0.70, null, true)] // 104 %
    [InlineData(0.73, null, false)] // 106 %
    [InlineData(0.5, 0.8, true)] // 83 %
    [InlineData(0.5, 0.75, false)]
    public async Task WhenTheRecordedEnergyDoesNotFitIntoTheCar_ThenItsLevelIsUnknown(double level, double? chargeLimit, bool isKnown)
    {
        // Arrange: 22.08 kWh are 33.12 points.
        var house = CreateHouse(chargingFrom: 26, chargingTo: 28).Record("/Car/Level", At(17), (decimal)level);
        if (chargeLimit is { } limit)
        {
            house.Record("/Car/Limit", At(17), (decimal)limit);
        }

        // Act
        var results = await SimulateAsync(house, 34);

        // Assert
        Assert.Equal(isKnown ? (decimal)level : null, results.Sessions.Single().Vehicle!.LevelAtPlugIn);
    }

    [Fact]
    public async Task WhenTheRecordedEnergyDoesNotFitLater_ThenTheManagerHasStillActedOnTheReadings()
    {
        // Arrange: the real car charges from 18:30 and reports 30 % at 19:00. In the morning it has got more than fits into it.
        var house = CreateHouse(chargingFrom: 18.5, chargingTo: 28).Record("/Car/Level", At(19), 0.3m).Record("/Car/Limit", At(17), 0.6m);

        // Act
        var before = (await SimulateAsync(house, 20)).Sessions.Single();
        var after = (await SimulateAsync(house, 34)).Sessions.Single();

        // Assert: what happens at night does not change what the manager did in the evening. Only the level is not shown.
        Assert.Equal((0.2172m, At(19)), (before.Vehicle!.LevelAtPlugIn, before.WithManager.StartedAt));
        Assert.Equal((null, At(19)), (after.Vehicle!.LevelAtPlugIn, after.WithManager.StartedAt));
        Assert.Null(after.WithManager.Level);
    }

    [Fact]
    public async Task WhenTheCarIsAboveItsLimitWithoutCharging_ThenItsLevelIsKnown()
    {
        // Arrange: the owner has lowered the limit.
        var house = CreateHouse(chargingFrom: 33, chargingTo: 33).Record("/Car/Level", At(17), 0.95m).Record("/Car/Limit", At(17), 0.8m);

        // Act
        var results = await SimulateAsync(house, 34);

        // Assert
        Assert.Equal(0.95m, results.Sessions.Single().Vehicle!.LevelAtPlugIn);
    }

    [Fact]
    public async Task WhenTheLimitIsRaisedAfterThePlugIn_ThenItCountsFromThenOn()
    {
        // Arrange: the car has 20 % and a limit of 20 % until 22:00.
        var house = CreateHouse(chargingFrom: 26, chargingTo: 28)
            .Record("/Car/Level", At(17), 0.2m).Record("/Car/Limit", At(3), 0.2m).Record("/Car/Limit", At(22), 0.8m);

        // Act
        var closed = await SimulateAsync(house, 34);
        var open = await SimulateAsync(house, 25);

        // Assert: while it is plugged in, it wants the 60 points up to the new limit.
        Assert.Equal((0.2m, At(22)), (closed.Sessions.Single().Vehicle!.LevelAtPlugIn, closed.Sessions.Single().WithManager.StartedAt));
        Assert.Equal(40_000m, open.Sessions.Single().WithManager.Energy.Total + open.Sessions.Single().WithManager.MissingEnergy, 6);
    }

    private static async Task<SimulationComparison> SimulateAsync(RecordedHouse house, double until)
    {
        var charger = new RecordedCharger("Car", "/Charger/Power", "/Charger/IsPluggedIn", TimeSpan.Zero);
        var vehicle = new RecordedVehicle("Car", "Car", "/Car/Level", "/Car/Limit", "/Car/IsPluggedIn", "/Car/IsCharging");
        var load = SimulatedLoad.Create(charger, phases: 3, maximumCurrent: 16m, EnergySite.DefaultVoltage) with
        {
            Vehicles = new SimulatedVehicles([new SimulatedVehicle(vehicle, 60_000m, 0.9m, 0.3m)], WhenUnknown.SurplusOnly)
        };
        var engine = new SimulationEngine(
            new SimulationOptions(new SiteOptions(), Battery: null, [load], [], ConstructedHouse.CreateTariff(0.3m, 0.1m), TimeZoneInfo.Utc));
        var sources = new RecordedSources([new("/Grid", false)], [], true, [], [charger]) { Vehicles = [vehicle] };
        return engine.Run(engine.Start(Start), await house.ReadAsync(sources, Start, At(until))).Results;
    }

    private static RecordedHouse CreateHouse(double chargingFrom, double chargingTo)
    {
        var house = new RecordedHouse(Start.AddHours(-1), At(36))
            .Record("/Grid", Start.AddHours(-1), 20_000m)
            .RecordPluggedIn("/Charger/IsPluggedIn", Start.AddHours(-1), false)
            .RecordPluggedIn("/Charger/IsPluggedIn", At(18), true)
            .RecordPluggedIn("/Charger/IsPluggedIn", At(32), false)
            .Record("/Charger/Power", Start.AddHours(-1), 0m);
        return chargingFrom < chargingTo
            ? house.Record("/Charger/Power", At(chargingFrom), 11_040m).Record("/Charger/Power", At(chargingTo), 0m)
            : house;
    }

    private static DateTimeOffset At(double hour) => Start + TimeSpan.FromMinutes(Math.Round(hour * 60));
}
