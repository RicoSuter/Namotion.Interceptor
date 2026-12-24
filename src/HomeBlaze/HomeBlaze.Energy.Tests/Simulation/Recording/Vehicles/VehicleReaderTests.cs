using HomeBlaze.Energy.Loads.Vehicles.Levels;
using HomeBlaze.Energy.Simulation.Recording;
using HomeBlaze.Energy.Simulation.Recording.Sources;
using HomeBlaze.Energy.Simulation.Recording.Vehicles;
using HomeBlaze.Energy.Tests.Testing;

namespace HomeBlaze.Energy.Tests.Simulation.Recording.Vehicles;

/// <summary>
/// A car that is plugged in from 18:00 to 08:00 of the next day and charges from 20:00 to 22:00.
/// </summary>
public class VehicleReaderTests
{
    private static readonly DateTimeOffset Start = new(2026, 6, 15, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task WhenTheCarReportsBeforeAndAfterThePlugIn_ThenAllItsReadingsUntilTheUnplugAreThere()
    {
        // Arrange
        var house = CreateHouse()
            .Record("/Small/Level", At(16), 0.7m).Record("/Small/Level", At(17), 0.6m).Record("/Small/Level", At(20.5), 0.5m)
            .Record("/Small/Level", At(21), 0.55m).Record("/Small/Level", At(32.5), 0.6m)
            .Record("/Small/Limit", At(3), 0.8m).Record("/Small/Limit", At(19), 0.9m);

        // Act
        var readings = (await ReadAsync(house, "Small"))!;

        // Assert: it charges with 11 kW from 20:00 to 22:00.
        Assert.Equal(("Small", new VehicleReading(0.6m, At(17))), (readings.VehicleName, readings.AtPlugIn));
        Assert.Equal([new VehicleReading(0.5m, At(20.5)), new VehicleReading(0.55m, At(21))], readings.SincePlugIn.ToArray());
        Assert.Equal((5_500m, 11_000m, 22_000m), (readings.EnergyUntilFirstReading, readings.EnergySinceLastReading, readings.Energy));
        Assert.Equal((null, 0.8m, 0.9m), (readings.GetChargeLimit(At(2)), readings.GetChargeLimit(At(18.9)), readings.GetChargeLimit(At(19))));
    }

    [Fact]
    public async Task WhenTheCarReportsOnlyBeforeThePlugIn_ThenThisReadingIsThereHoweverOldItIs()
    {
        // Arrange: whether it is outdated depends on the last unplugging, which the simulation knows.
        var house = CreateHouse().Record("/Small/Level", At(1), 0.6m);

        // Act
        var readings = (await ReadAsync(house, "Small"))!;

        // Assert
        Assert.Equal(new VehicleReading(0.6m, At(1)), readings.AtPlugIn);
        Assert.Empty(readings.SincePlugIn);
        Assert.Equal((0m, 22_000m), (readings.EnergyUntilFirstReading, readings.EnergySinceLastReading));
        Assert.Null(readings.GetChargeLimit(At(30)));
    }

    [Fact]
    public async Task WhenAValueIsNoShare_ThenItIsLeftOut()
    {
        // Arrange
        var house = CreateHouse()
            .Record("/Small/Level", At(16), 0.6m).Record("/Small/Level", At(17), 60m).Record("/Small/Level", At(19), -0.1m)
            .Record("/Small/Level", At(21), 0.7m).Record("/Small/Level", At(23), 1.2m).Record("/Small/Limit", At(3), 80m);

        // Act
        var readings = (await ReadAsync(house, "Small"))!;

        // Assert
        Assert.Equal(new VehicleReading(0.6m, At(16)), readings.AtPlugIn);
        Assert.Equal([new VehicleReading(0.7m, At(21))], readings.SincePlugIn.ToArray());
        Assert.Empty(readings.ChargeLimits);
    }

    [Fact]
    public async Task WhenTheCarOnlyReportsPercent_ThenItsWholeHistoryIsNotSearched()
    {
        // Arrange
        var house = CreateHouse();
        for (var minute = 0; minute < 600; minute++)
        {
            house.Record("/Small/Level", At(minute / 60d), 60m);
        }

        var store = new ObservedHistoryStore(house.Store);

        // Act
        var timeline = await new TimelineReader(() => [store])
            .ReadAsync(CreateSources("Small"), Start, At(34), RecordedHouse.Step, CancellationToken.None);

        // Assert
        Assert.Null(timeline.Sessions.Single().Readings!.AtPlugIn);
        Assert.InRange(store.SearchCount, 1, 50);
    }

    [Fact]
    public async Task WhenTheReadingArrivesAfterTheTimeWasRead_ThenTheNextReadFindsIt()
    {
        // Arrange: measured at 17:00 and received at 19:30.
        var house = CreateHouse();
        house.Now = At(19.1);
        var reader = new TimelineReader(() => [house.Store]);
        var sources = CreateSources("Small");
        var before = await reader.ReadAsync(sources, Start, At(19), RecordedHouse.Step, CancellationToken.None);

        // Act
        house.Record("/Small/Level", At(17), 0.6m);
        house.Now = At(19.6);
        var after = await reader.ReadAsync(sources, before.ContinueFrom, At(19.5), RecordedHouse.Step, CancellationToken.None);

        // Assert
        Assert.Null(before.Sessions.Single().Readings!.AtPlugIn);
        Assert.Equal(new VehicleReading(0.6m, At(17)), after.Sessions.Single().Readings!.AtPlugIn);
    }

    [Theory]
    [InlineData(18.5, 32, 0, 1, 0, 0, "Small")] // the plug, reported late
    [InlineData(26, 32, 0, 1, 0, 0, null)] // less than half of the time
    [InlineData(18, 32, 18, 32, 0, 0, null)] // both are plugged in, maybe the other one at another charger
    [InlineData(18, 32, 18, 32, 20, 22, "Small")] // only one of them charges
    [InlineData(0, 1, 0, 1, 20.5, 22, "Small")] // reports no plug, but the charging
    [InlineData(0, 1, 18, 32, 0, 0, "Large")]
    [InlineData(0, 1, 18, 32, 20, 22, "Large")] // the other one charges at work
    [InlineData(0, 1, 0, 1, 0, 1, null)]
    public async Task WhenTheChargerHasTwoCars_ThenTheOneCountsThatFitsTheSession(
        double smallFrom, double smallTo, double largeFrom, double largeTo, double smallChargingFrom, double smallChargingTo, string? expected)
    {
        // Arrange
        var house = CreateHouse().Record("/Small/Level", At(17), 0.2m).Record("/Large/Level", At(17), 0.4m);
        RecordPeriod(house, "/Small/IsPluggedIn", smallFrom, smallTo);
        RecordPeriod(house, "/Large/IsPluggedIn", largeFrom, largeTo);
        RecordPeriod(house, "/Small/IsCharging", smallChargingFrom, smallChargingTo);

        // Act
        var readings = await ReadAsync(house, "Small", "Large");

        // Assert
        Assert.Equal(expected, readings?.VehicleName);
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, "Large")]
    public async Task WhenTheCarIsStillPluggedInAtAnotherWallbox_ThenItDoesNotCountAtThisOne(bool hasTwoCars, string? expected)
    {
        // Arrange: the small car comes to the second wallbox at 17:00 and says so. At 18:00 the other one comes to the first wallbox and says nothing.
        var house = CreateHouse().Record("/Small/Level", At(16), 0.2m).Record("/Large/Level", At(16), 0.4m).Record("/Second/Power", Start.AddHours(-1), 0m);
        RecordPeriod(house, "/Second/IsPluggedIn", 17, 33);
        RecordPeriod(house, "/Small/IsPluggedIn", 17.01, 33);

        // Act
        var timeline = await house.ReadAsync(CreateTwoChargers(hasTwoCars ? ["Small", "Large"] : ["Small"]), Start, At(34));

        // Assert
        Assert.Equal([("Second", "Small"), ("Car", expected)], timeline.Sessions.Select(session => (session.LoadId, session.Readings?.VehicleName)));
    }

    [Fact]
    public async Task WhenTwoCarsComeHomeOneAfterTheOther_ThenEachCountsAtItsWallbox()
    {
        // Arrange: both are set up at both wallboxes and charge at the same time.
        var house = CreateHouse().Record("/Second/Power", Start.AddHours(-1), 0m);
        RecordPeriod(house, "/Second/IsPluggedIn", 17, 33);
        RecordPeriod(house, "/Small/IsPluggedIn", 16.99, 33); // some seconds before the wallbox
        RecordPeriod(house, "/Large/IsPluggedIn", 18.5, 32);
        RecordPeriod(house, "/Small/IsCharging", 17, 24);
        RecordPeriod(house, "/Large/IsCharging", 18.5, 24);

        // Act
        var timeline = await house.ReadAsync(CreateTwoChargers(["Small", "Large"]), Start, At(34));

        // Assert
        Assert.Equal([("Second", "Small"), ("Car", "Large")], timeline.Sessions.Select(session => (session.LoadId, session.Readings?.VehicleName)));
    }

    [Theory]
    [InlineData(17, 18 + 1 / 60d, null, 34, "Small", "Large")] // the silent one first, the other one says it at once
    [InlineData(17, 18 + 5 / 60d, null, 34, "Small", "Large")] // or with its next report after 5 min
    [InlineData(17, 18 + 5 / 60d, 21d, 34, "Small", "Large")] // the late one has reported as well
    [InlineData(17, 18 + 5 / 60d, 21d, 18.5, "Small", "Large")] // already after half an hour
    [InlineData(17, 17 + 1 / 60d, null, 34, "Large", "Small")] // the silent one second
    [InlineData(17, 17 + 5 / 60d, 24d, 34, "Large", "Small")]
    [InlineData(17.95, 18 + 1 / 60d, null, 34, null, null)] // within the same minutes nobody can tell
    [InlineData(17.95, 18 + 1 / 60d, 21d, 34, null, null)]
    public async Task WhenOneOfTwoCarsReportsLate_ThenBothCountWhereTheyAre(
        double secondPluggedInAt, double largeReportsAt, double? smallReportsAt, double until, string? atSecond, string? atFirst)
    {
        // Arrange: both are set up at both wallboxes. The first one gets its car at 18:00.
        var house = CreateHouse().Record("/Second/Power", Start.AddHours(-1), 0m);
        RecordPeriod(house, "/Second/IsPluggedIn", secondPluggedInAt, 33);
        RecordPeriod(house, "/Large/IsPluggedIn", largeReportsAt, atFirst == "Large" ? 32 : 33);
        house.RecordPluggedIn("/Small/IsPluggedIn", Start.AddHours(-1), false);
        if (smallReportsAt is { } hour)
        {
            house.RecordPluggedIn("/Small/IsPluggedIn", At(hour), true);
        }

        // Act
        var timeline = await house.ReadAsync(CreateTwoChargers(["Small", "Large"]), Start, At(until));

        // Assert
        Assert.Equal([("Second", atSecond), ("Car", atFirst)], timeline.Sessions.Select(session => (session.LoadId, session.Readings?.VehicleName)));
    }

    [Fact]
    public async Task WhenBothCarsReportWithinMinutesOfTheirPlugIns_ThenTheFirstReportTellsThemApart()
    {
        // Arrange: at 17:54 and at 18:00, both report every minute.
        var house = CreateHouse().Record("/Second/Power", Start.AddHours(-1), 0m);
        RecordPeriod(house, "/Second/IsPluggedIn", 17.9, 33);
        RecordPeriod(house, "/Small/IsPluggedIn", 17.91, 33);
        RecordPeriod(house, "/Large/IsPluggedIn", 18.01, 32);

        // Act
        var timeline = await house.ReadAsync(CreateTwoChargers(["Small", "Large"]), Start, At(34));

        // Assert
        Assert.Equal([("Second", "Small"), ("Car", "Large")], timeline.Sessions.Select(session => (session.LoadId, session.Readings?.VehicleName)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public async Task WhenACarSaysForAMomentThatItIsUnpluggedWhileTheOtherOneComesHome_ThenItStaysWhereItIs(int minutes)
    {
        // Arrange: the small car is at home since 17:00 and says it again at 18:01. The silent large one comes home at 18:00.
        var house = CreateHouse().Record("/Second/Power", Start.AddHours(-1), 0m);
        RecordPeriod(house, "/Second/IsPluggedIn", 17, 33);
        RecordPeriod(house, "/Small/IsPluggedIn", 17.01, 33);
        RecordGap(house, "/Small/IsPluggedIn", At(18).AddMinutes(1 - minutes), At(18).AddMinutes(1));

        // Act
        var timeline = await house.ReadAsync(CreateTwoChargers(["Small", "Large"]), Start, At(34));

        // Assert
        Assert.Equal([("Second", "Small"), ("Car", "Large")], timeline.Sessions.Select(session => (session.LoadId, session.Readings?.VehicleName)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(18)] // as the next piece of a long time
    public async Task WhenARangeStartsWithThePlugIn_ThenTheReportThatFollowsTellsWhichCarItIs(int from)
    {
        // Arrange: the small car reports its plug one minute after the wallbox. The large one is plugged in somewhere else all the time.
        var house = CreateHouse().Record("/Second/Power", Start.AddHours(-1), 0m).RecordPluggedIn("/Second/IsPluggedIn", Start.AddHours(-1), false)
            .RecordPluggedIn("/Large/IsPluggedIn", Start.AddHours(-1), true);
        RecordPeriod(house, "/Small/IsPluggedIn", 18 + 1 / 60d, 33);

        // Act
        var timeline = await house.ReadAsync(CreateTwoChargers(["Small", "Large"], delayMinutes: 0), At(from), At(34));

        // Assert
        Assert.Equal("Small", timeline.Sessions.Single().Readings?.VehicleName);
    }

    [Fact]
    public async Task WhenACarWasAlreadyPluggedInAtTheStart_ThenItDoesNotCountAtTheOtherWallbox()
    {
        // Arrange: the small car has said it since the day before, the large one never does.
        var house = CreateHouse().Record("/Second/Power", Start.AddHours(-1), 0m)
            .RecordPluggedIn("/Second/IsPluggedIn", Start.AddHours(-1), true).RecordPluggedIn("/Small/IsPluggedIn", Start.AddHours(-1), true);

        // Act
        var timeline = await house.ReadAsync(CreateTwoChargers(["Small", "Large"]), Start, At(34));

        // Assert
        Assert.Equal([("Second", "Small"), ("Car", "Large")], timeline.Sessions.Select(session => (session.LoadId, session.Readings?.VehicleName)));
    }

    [Theory]
    [InlineData(28, "Small")] // until 04:00, while the car at the wallbox stays until 08:00
    [InlineData(31.97, "Large")] // two minutes before the wallbox, so it has left
    public async Task WhenACarSaysThatItWasUnpluggedWhileTheSessionGoesOn_ThenItWasSomewhereElse(double largeUnpluggedAt, string expected)
    {
        // Arrange: the silent small car is at home since 18:00. The large one is plugged in at 19:00, maybe somewhere else.
        var house = CreateHouse().Record("/Second/Power", Start.AddHours(-1), 0m).RecordPluggedIn("/Second/IsPluggedIn", Start.AddHours(-1), false);
        RecordPeriod(house, "/Large/IsPluggedIn", 19, largeUnpluggedAt);

        // Act
        var timeline = await house.ReadAsync(CreateTwoChargers(["Small", "Large"]), Start, At(34));

        // Assert
        Assert.Equal(expected, timeline.Sessions.Single().Readings?.VehicleName);
    }

    [Theory]
    [InlineData(true, "Small")] // then it comes home to the other wallbox
    [InlineData(false, null)] // or is plugged in somewhere else again, or only said something wrong in between
    public async Task WhenACarWasUnpluggedForAWhileDuringTheSession_ThenItDoesNotCountThere(bool comesHome, string? expected)
    {
        // Arrange: the silent small car is at home since 18:00. The large one is plugged in at 18:03 somewhere else, until 22:00.
        var house = CreateHouse().Record("/Second/Power", Start.AddHours(-1), 0m).RecordPluggedIn("/Second/IsPluggedIn", Start.AddHours(-1), false);
        RecordPeriod(house, "/Large/IsPluggedIn", 18.05, 22);
        house.RecordPluggedIn("/Large/IsPluggedIn", At(23.02), true);
        if (comesHome)
        {
            house.RecordPluggedIn("/Second/IsPluggedIn", At(23), true);
        }

        // Act
        var timeline = await house.ReadAsync(CreateTwoChargers(["Small", "Large"]), Start, At(34));

        // Assert
        Assert.Equal(expected, timeline.Sessions[0].Readings?.VehicleName);
        Assert.Equal(comesHome ? "Large" : null, timeline.Sessions.ElementAtOrDefault(1)?.Readings?.VehicleName);
    }

    [Fact]
    public async Task WhenACarThatWasPluggedInAtTheStartIsUnplugged_ThenTheSessionThatGoesOnIsNotItsOwn()
    {
        // Arrange: somebody is at the second wallbox since the day before, but the large car leaves at 20:00 from where it was.
        var house = CreateHouse().Record("/Second/Power", Start.AddHours(-1), 0m)
            .RecordPluggedIn("/Second/IsPluggedIn", Start.AddHours(-1), true)
            .RecordPluggedIn("/Large/IsPluggedIn", Start.AddHours(-1), true).RecordPluggedIn("/Large/IsPluggedIn", At(20), false);

        // Act
        var timeline = await house.ReadAsync(CreateTwoChargers(["Small", "Large"]), Start, At(34));

        // Assert: nothing tells where the small one is.
        Assert.Equal([null, null], timeline.Sessions.Select(session => session.Readings?.VehicleName));
    }

    [Fact]
    public async Task WhenTheCarSaysLateThatItIsPluggedIn_ThenNobodyKnowsAtWhichWallbox()
    {
        // Arrange: the small car says it at 19:00, when cars are plugged in at both.
        var house = CreateHouse().Record("/Second/Power", Start.AddHours(-1), 0m);
        RecordPeriod(house, "/Second/IsPluggedIn", 17, 33);
        RecordPeriod(house, "/Small/IsPluggedIn", 19, 33);

        // Act
        var timeline = await house.ReadAsync(CreateTwoChargers(["Small"]), Start, At(34));

        // Assert: so it counts at both, as a single car always does.
        Assert.All(timeline.Sessions, session => Assert.Equal("Small", session.Readings?.VehicleName));
    }

    [Fact]
    public async Task WhenAnOpenSessionIsReadAgain_ThenOnlyItsNewReadingsAreSearched()
    {
        // Arrange: a reading every minute.
        var house = CreateHouse();
        for (var minute = 0; minute < 600; minute++)
        {
            house.Record("/Small/Level", At(18 + minute / 60d), 0.2m + minute % 7 / 100m);
        }

        var store = new ObservedHistoryStore(house.Store);
        var reader = new TimelineReader(() => [store]);
        var sources = CreateSources("Small");
        var first = await reader.ReadAsync(sources, Start, At(26), RecordedHouse.Step, CancellationToken.None);
        var before = store.SearchCount;

        // Act
        var second = await reader.ReadAsync(sources, first.ContinueFrom, At(26.05), RecordedHouse.Step, CancellationToken.None);
        var single = await house.ReadAsync(sources, first.ContinueFrom, At(26.05));

        // Assert
        Assert.InRange(store.SearchCount - before, 1, 20);
        Assert.Equal(single.Sessions.Single().Readings!.SincePlugIn.ToArray(), second.Sessions.Single().Readings!.SincePlugIn.ToArray());
    }

    [Theory]
    [InlineData(1, 0.25, 1)] // the phases of the car before are still there for a quarter of the charging
    [InlineData(1, 1.75, 3)]
    [InlineData(2, 0.25, 3)] // a load has one or three phases, so two are not known
    public async Task WhenTheChargerReportsThePhases_ThenMostOfTheChargingDecides(int phases, double hours, int expected)
    {
        // Arrange
        var house = CreateHouse().Record("/Car/Phases", At(1), 3m).Record("/Car/Phases", At(20 + hours), phases);

        // Act
        var timeline = await house.ReadAsync(CreateSources("Small"), Start, At(34));

        // Assert
        Assert.Equal(expected, timeline.Sessions.Single().Phases);
    }

    [Fact]
    public async Task WhenTheCarHasNotCharged_ThenItsPhasesAreNotKnown()
    {
        // Arrange
        var house = CreateHouse().Record("/Car/Phases", At(1), 1m);

        // Act
        var timeline = await house.ReadAsync(CreateSources("Small"), Start, At(19));

        // Assert
        Assert.Null(timeline.Sessions.Single().Phases);
    }

    private static async Task<SessionReadings?> ReadAsync(RecordedHouse house, params string[] vehicles) =>
        (await house.ReadAsync(CreateSources(vehicles), Start, At(34))).Sessions.Single().Readings;

    private static RecordedHouse CreateHouse()
    {
        var house = new RecordedHouse(Start.AddHours(-1), At(36)).Record("/Grid", Start.AddHours(-1), 500m);
        RecordPeriod(house, "/Car/IsPluggedIn", 18, 32);
        return house.Record("/Car/Power", Start.AddHours(-1), 0m).Record("/Car/Power", At(20), 11_000m).Record("/Car/Power", At(22), 0m);
    }

    private static void RecordGap(RecordedHouse house, string path, DateTimeOffset from, DateTimeOffset to) =>
        house.RecordPluggedIn(path, from, false).RecordPluggedIn(path, to, true);

    private static void RecordPeriod(RecordedHouse house, string path, double from, double to) =>
        house.RecordPluggedIn(path, Start.AddHours(-1), false).RecordPluggedIn(path, At(from), true).RecordPluggedIn(path, At(to), false);

    private static RecordedSources CreateSources(params string[] vehicles) => new(
        [new("/Grid", false)], [], true, [], [new RecordedCharger("Car", "/Car/Power", "/Car/IsPluggedIn", TimeSpan.Zero) { PhasesPath = "/Car/Phases" }])
    {
        Vehicles = [.. vehicles.Select(name =>
            new RecordedVehicle("Car", name, $"/{name}/Level", $"/{name}/Limit", $"/{name}/IsPluggedIn", $"/{name}/IsCharging"))]
    };

    private static RecordedSources CreateTwoChargers(string[] vehicles, int delayMinutes = 2)
    {
        var first = CreateSources(vehicles);
        return new RecordedSources(
            first.Grid, first.Production, first.ProductionIncludesBattery, first.Batteries,
            [.. first.Chargers, new RecordedCharger("Second", "/Second/Power", "/Second/IsPluggedIn", TimeSpan.FromMinutes(delayMinutes))])
        {
            Vehicles = [.. first.Vehicles, .. first.Vehicles.Select(vehicle => vehicle with { LoadId = "Second" })]
        };
    }

    private static DateTimeOffset At(double hour) => Start.AddHours(hour);
}
