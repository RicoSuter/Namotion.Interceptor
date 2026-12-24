using HomeBlaze.Energy.Simulation.Recording;
using HomeBlaze.Energy.Simulation.Recording.Sources;
using HomeBlaze.Energy.Tests.Testing;

namespace HomeBlaze.Energy.Tests.Simulation.Recording;

public class ChargingSessionTests
{
    private const string PowerPath = "/Car/Power";
    private const string PlugPath = "/Car/IsPluggedIn";

    private static readonly DateTimeOffset Start = new(2026, 6, 15, 0, 0, 0, TimeSpan.Zero);

    private static readonly RecordedSources Sources =
        CreateSources(new RecordedCharger("Car", PowerPath, PlugPath, TimeSpan.FromMinutes(2)));

    [Fact]
    public async Task WhenACarChargesOverMidnightAndSeveralChunks_ThenItIsOneSession()
    {
        // Arrange: plugged in for 2 days, 11 kW for 2 h over the first midnight.
        var pluggedInAt = Start.AddHours(20);
        var unpluggedAt = pluggedInAt.AddDays(2);
        var house = CreateHouse(Start.AddDays(4))
            .RecordPluggedIn(PlugPath, pluggedInAt, true)
            .Record(PowerPath, Start.AddHours(23), 11_000m)
            .Record(PowerPath, Start.AddHours(25), 0m)
            .RecordPluggedIn(PlugPath, unpluggedAt, false);

        // Act
        var timeline = await house.ReadAsync(Sources, Start, Start.AddDays(3));

        // Assert
        var session = Assert.Single(timeline.Sessions);
        Assert.Equal(
            new ChargingSession("Car", pluggedInAt, unpluggedAt, 22_000m, 11_000m, Start.AddHours(23), Start.AddHours(25), 1m),
            session);
    }

    [Fact]
    public async Task WhenACarDoesNotCharge_ThenItsSessionIsKept()
    {
        // Arrange
        var house = CreateHouse(Start.AddHours(4))
            .RecordPluggedIn(PlugPath, Start.AddHours(1), true)
            .RecordPluggedIn(PlugPath, Start.AddHours(2), false);

        // Act
        var timeline = await house.ReadAsync(Sources, Start, Start.AddHours(3));

        // Assert
        Assert.Equal(
            [new ChargingSession("Car", Start.AddHours(1), Start.AddHours(2), 0m, 0m, null, null, 1m)],
            timeline.Sessions.ToArray());
    }

    [Theory]
    [InlineData(60, 1)]
    [InlineData(150, 1)]
    [InlineData(180, 2)]
    [InlineData(600, 2)]
    public async Task WhenTheCarIsUnpluggedForAShortTime_ThenTheSessionContinues(int seconds, int expectedSessions)
    {
        // Arrange
        var house = CreateHouse(Start.AddHours(4))
            .RecordPluggedIn(PlugPath, Start.AddHours(1), true)
            .RecordPluggedIn(PlugPath, Start.AddHours(2), false)
            .RecordPluggedIn(PlugPath, Start.AddHours(2).AddSeconds(seconds), true)
            .RecordPluggedIn(PlugPath, Start.AddHours(2.5), false);

        // Act
        var timeline = await house.ReadAsync(Sources, Start, Start.AddHours(3));

        // Assert
        Assert.Equal(expectedSessions, timeline.Sessions.Length);
        Assert.Equal(Start.AddHours(1), timeline.Sessions[0].PluggedInAt);
        Assert.Equal(Start.AddHours(2.5), timeline.Sessions[^1].UnpluggedAt);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhenThePlugStateIsUnknown_ThenTheLastKnownOneHolds(bool isPluggedIn)
    {
        // Arrange: the charger is offline for an hour.
        var house = CreateHouse(Start.AddHours(5))
            .RecordPluggedIn(PlugPath, Start.AddHours(1), isPluggedIn)
            .RecordPluggedIn(PlugPath, Start.AddHours(2), null)
            .RecordPluggedIn(PlugPath, Start.AddHours(3), isPluggedIn)
            .RecordPluggedIn(PlugPath, Start.AddHours(3.5), false);

        // Act
        var timeline = await house.ReadAsync(Sources, Start, Start.AddHours(4));

        // Assert
        Assert.Equal(
            isPluggedIn ? [new ChargingSession("Car", Start.AddHours(1), Start.AddHours(3.5), 0m, 0m, null, null, 1m)] : [],
            timeline.Sessions.ToArray());
    }

    [Fact]
    public async Task WhenTheCarIsPluggedInBeforeTheRange_ThenTheSessionStartsWithTheRange()
    {
        // Arrange: the state was recorded hours before the range and is unknown since then.
        var house = CreateHouse(Start.AddHours(10))
            .RecordPluggedIn(PlugPath, Start.AddHours(1), true)
            .RecordPluggedIn(PlugPath, Start.AddHours(2), null)
            .Record(PowerPath, Start.AddHours(3), 4_000m);

        // Act
        var timeline = await house.ReadAsync(Sources, Start.AddHours(5), Start.AddHours(6));

        // Assert
        Assert.Equal(
            [new ChargingSession("Car", Start.AddHours(5), null, 4_000m, 4_000m, Start.AddHours(5), null, 1m)],
            timeline.Sessions.ToArray());
    }

    [Fact]
    public async Task WhenTheRangeEndsShortlyAfterTheUnplug_ThenTheSessionIsStillOpen()
    {
        // Arrange
        var house = CreateHouse(Start.AddHours(4))
            .RecordPluggedIn(PlugPath, Start.AddHours(1), true)
            .RecordPluggedIn(PlugPath, Start.AddHours(2), false);

        // Act
        var open = await house.ReadAsync(Sources, Start, Start.AddHours(2).AddSeconds(150));
        var closed = await house.ReadAsync(Sources, Start, Start.AddHours(2).AddSeconds(180));

        // Assert
        Assert.Null(Assert.Single(open.Sessions).UnpluggedAt);
        Assert.Equal(Start.AddHours(2), Assert.Single(closed.Sessions).UnpluggedAt);
    }

    [Fact]
    public async Task WhenThePowerIsReportedAroundThePluggedInTime_ThenItBelongsToTheSession()
    {
        // Arrange: 6 kW from 1 min before the plug in until 2 min after the unplug.
        var house = CreateHouse(Start.AddHours(4))
            .Record(PowerPath, Start.AddMinutes(59), 6_000m).Record("/Grid", Start.AddMinutes(59), 6_400m)
            .RecordPluggedIn(PlugPath, Start.AddHours(1), true)
            .RecordPluggedIn(PlugPath, Start.AddHours(2), false)
            .Record(PowerPath, Start.AddMinutes(122), 0m).Record("/Grid", Start.AddMinutes(122), 400m);

        // Act
        var timeline = await house.ReadAsync(Sources, Start, Start.AddHours(3));

        // Assert: 63 min with 6 kW, and nothing of it is base load.
        Assert.Equal(
            [new ChargingSession("Car", Start.AddHours(1), Start.AddHours(2), 6_300m, 6_000m, Start.AddMinutes(59), Start.AddMinutes(122), 1m)],
            timeline.Sessions.ToArray());
        Assert.All(Enumerable.Range(0, timeline.Count), index => Assert.Equal(400m, GetBaseLoad(timeline, index)));
    }

    [Fact]
    public async Task WhenTheDelaysOfTwoSessionsOverlap_ThenThePowerBetweenThemBelongsToTheFirstOnly()
    {
        // Arrange: 4 min between two sessions with a delay of 5 min, 6 kW all the time.
        var sources = CreateSources(new RecordedCharger("Car", PowerPath, PlugPath, TimeSpan.FromMinutes(5)));
        var house = CreateHouse(Start.AddHours(4))
            .RecordPluggedIn(PlugPath, Start.AddHours(1), true)
            .Record(PowerPath, Start.AddHours(1), 6_000m).Record("/Grid", Start.AddHours(1), 6_400m)
            .RecordPluggedIn(PlugPath, Start.AddMinutes(90), false)
            .RecordPluggedIn(PlugPath, Start.AddMinutes(94), true)
            .RecordPluggedIn(PlugPath, Start.AddMinutes(120), false)
            .Record(PowerPath, Start.AddHours(2), 0m).Record("/Grid", Start.AddHours(2), 400m);

        // Act
        var timeline = await house.ReadAsync(sources, Start, Start.AddHours(3));

        // Assert: 34 min and 26 min with 6 kW
        Assert.Equal([3_400m, 2_600m], timeline.Sessions.Select(session => session.Energy));
    }

    [Fact]
    public async Task WhenTheRangeEndsWithinTheDelayAfterTheUnplug_ThenTheSessionIsStillOpen()
    {
        // Arrange: the charger can report power of the session until 5 min after the unplug.
        var sources = CreateSources(new RecordedCharger("Car", PowerPath, PlugPath, TimeSpan.FromMinutes(5)));
        var house = CreateHouse(Start.AddHours(4))
            .RecordPluggedIn(PlugPath, Start.AddHours(1), true)
            .RecordPluggedIn(PlugPath, Start.AddHours(2), false);

        // Act
        var open = await house.ReadAsync(sources, Start, Start.AddMinutes(124));
        var closed = await house.ReadAsync(sources, Start, Start.AddMinutes(125));

        // Assert
        Assert.Null(Assert.Single(open.Sessions).UnpluggedAt);
        Assert.Equal(Start.AddHours(1), open.ContinueFrom);
        Assert.Equal(Start.AddHours(2), Assert.Single(closed.Sessions).UnpluggedAt);
        Assert.Equal(Start.AddMinutes(125), closed.ContinueFrom);
    }

    [Fact]
    public async Task WhenThereIsPowerLongAfterTheUnplug_ThenItStaysInTheBaseLoad()
    {
        // Arrange: 1 kW from 10 min after the unplug.
        var house = CreateHouse(Start.AddHours(4))
            .RecordPluggedIn(PlugPath, Start.AddHours(1), true)
            .RecordPluggedIn(PlugPath, Start.AddHours(2), false)
            .Record(PowerPath, Start.AddMinutes(130), 1_000m).Record("/Grid", Start.AddMinutes(130), 1_400m);

        // Act
        var timeline = await house.ReadAsync(Sources, Start, Start.AddHours(3));

        // Assert
        Assert.Equal(0m, Assert.Single(timeline.Sessions).Energy);
        Assert.Equal(0m, timeline.GetChargingPower(0, 300));
        Assert.Equal(1_400m, GetBaseLoad(timeline, 300));
    }

    [Fact]
    public async Task WhenTheChargerHasNoDelayAndTheCarLeavesWithinAStep_ThenTheStepStillBelongsToTheSession()
    {
        // Arrange: the plug state of a step is the one at its end, the car charges for the first 15 s of it.
        var sources = CreateSources(new RecordedCharger("Car", PowerPath, PlugPath, TimeSpan.Zero));
        var leavesAt = Start.AddHours(2).AddSeconds(15);
        var house = CreateHouse(Start.AddHours(4))
            .RecordPluggedIn(PlugPath, Start.AddHours(1), true)
            .Record(PowerPath, Start.AddHours(1), 6_000m).Record("/Grid", Start.AddHours(1), 6_400m)
            .RecordPluggedIn(PlugPath, leavesAt, false)
            .Record(PowerPath, leavesAt, 0m).Record("/Grid", leavesAt, 400m);

        // Act
        var timeline = await house.ReadAsync(sources, Start, Start.AddHours(3));

        // Assert: 1 h and 15 s with 6 kW
        Assert.Equal(6_025m, Assert.Single(timeline.Sessions).Energy);
        Assert.Equal(400m, GetBaseLoad(timeline, 240));
    }

    [Fact]
    public async Task WhenTheGridIsMissingWhileCharging_ThenTheEnergyIsThatOfTheCoveredSteps()
    {
        // Arrange: 2 h with 6 kW, 30 min of them without a grid reading.
        var house = CreateHouse(Start.AddHours(5))
            .RecordPluggedIn(PlugPath, Start.AddHours(1), true)
            .Record(PowerPath, Start.AddHours(1), 6_000m).Record("/Grid", Start.AddHours(1), 6_400m)
            .Record("/Grid", Start.AddHours(2), null).Record("/Grid", Start.AddHours(2.5), 6_400m)
            .Record(PowerPath, Start.AddHours(3), 0m).Record("/Grid", Start.AddHours(3), 400m);

        // Act
        var timeline = await house.ReadAsync(Sources, Start, Start.AddHours(4));

        // Assert
        var session = Assert.Single(timeline.Sessions);
        Assert.Equal(9_000m, session.Energy);
        Assert.Equal(5m / 6m, session.CoveredShare);
        Assert.Equal(Start.AddHours(3), session.ChargingEndedAt);
    }

    [Fact]
    public async Task WhenAGapIsPartlyWithinASession_ThenOnlyThisPartReducesTheCoveredShare()
    {
        // Arrange: plugged in from hour 1 to 2, no grid reading from minute 30 to 75.
        var house = CreateHouse(Start.AddHours(5))
            .RecordPluggedIn(PlugPath, Start.AddHours(1), true)
            .RecordPluggedIn(PlugPath, Start.AddHours(2), false)
            .Record("/Grid", Start.AddMinutes(30), null).Record("/Grid", Start.AddMinutes(75), 400m);

        // Act
        var timeline = await house.ReadAsync(Sources, Start, Start.AddHours(4));

        // Assert
        Assert.Equal(0.75m, Assert.Single(timeline.Sessions).CoveredShare);
    }

    [Fact]
    public async Task WhenAChargerReportsTooMuchForAShortTime_ThenTheMaximumPowerIsTheBestQuarterOfAnHour()
    {
        // Arrange: 1 h with 8 kW, 5 min with 11 kW in the middle of it.
        var house = CreateHouse(Start.AddHours(4))
            .RecordPluggedIn(PlugPath, Start.AddHours(1), true)
            .Record(PowerPath, Start.AddHours(1), 8_000m)
            .Record(PowerPath, Start.AddMinutes(80), 11_000m)
            .Record(PowerPath, Start.AddMinutes(85), 8_000m)
            .Record(PowerPath, Start.AddHours(2), 0m)
            .Record("/Grid", Start.AddHours(1), 20_000m);

        // Act
        var timeline = await house.ReadAsync(Sources, Start, Start.AddHours(3));

        // Assert: (5 min * 11 kW + 10 min * 8 kW) / 15 min
        Assert.Equal(9_000m, Assert.Single(timeline.Sessions).MaximumPower);
    }

    [Theory]
    [InlineData(6_000, 3_000, 4_500)]   // two times 5 min with a pause
    [InlineData(300, 300, 100)]         // never 500 W: 5 min in the best quarter of an hour of the session
    public async Task WhenACarChargesForLessThanAQuarterOfAnHour_ThenTheMaximumPowerIsAnAverage(int first, int second, int expected)
    {
        // Arrange
        var house = CreateHouse(Start.AddHours(4))
            .RecordPluggedIn(PlugPath, Start.AddHours(1), true)
            .Record(PowerPath, Start.AddHours(1), first).Record(PowerPath, Start.AddMinutes(65), 0m)
            .Record(PowerPath, Start.AddMinutes(100), second).Record(PowerPath, Start.AddMinutes(105), 0m)
            .Record("/Grid", Start.AddHours(1), 20_000m);

        // Act
        var timeline = await house.ReadAsync(Sources, Start, Start.AddHours(3));

        // Assert
        Assert.Equal(expected, Assert.Single(timeline.Sessions).MaximumPower);
    }

    [Theory]
    [InlineData(15, 60 * 2 + 15)]   // 15 s, three whole steps and 15 s
    [InlineData(20, 50)]            // 10 s, one whole step and 10 s
    [InlineData(20, 35)]            // 10 s and 25 s, so no whole step: the better one counts with 25 / 30
    public async Task WhenChargingStartsAndEndsWithinAStep_ThenThePartialStepsDoNotLowerTheMaximumPower(int startSecond, int seconds)
    {
        // Arrange
        var startedAt = Start.AddHours(1).AddSeconds(startSecond);
        var house = CreateHouse(Start.AddHours(4))
            .RecordPluggedIn(PlugPath, Start.AddHours(1), true)
            .Record(PowerPath, startedAt, 6_000m).Record(PowerPath, startedAt.AddSeconds(seconds), 0m)
            .Record("/Grid", Start.AddHours(1), 20_000m);

        // Act
        var timeline = await house.ReadAsync(Sources, Start, Start.AddHours(3));

        // Assert
        Assert.Equal(seconds == 35 ? 5_000m : 6_000m, Assert.Single(timeline.Sessions).MaximumPower);
    }

    [Fact]
    public async Task WhenTwoCarsCharge_ThenEachHasItsSessionsInTheOrderOfTheirPlugIn()
    {
        // Arrange
        var sources = CreateSources(
            Sources.Chargers[0],
            new RecordedCharger("Other", "/Other/Power", "/Other/IsPluggedIn", TimeSpan.FromMinutes(2)));
        var house = CreateHouse(Start.AddHours(4))
            .Record("/Other/Power", Start, 0m)
            .RecordPluggedIn(PlugPath, Start.AddHours(2), true)
            .Record(PowerPath, Start.AddHours(2), 4_000m)
            .RecordPluggedIn("/Other/IsPluggedIn", Start.AddHours(1), true)
            .Record("/Other/Power", Start.AddHours(1), 2_000m)
            .Record("/Grid", Start.AddHours(1), 2_400m)
            .Record("/Grid", Start.AddHours(2), 6_400m);

        // Act
        var timeline = await house.ReadAsync(sources, Start, Start.AddHours(3));

        // Assert
        Assert.Equal([("Other", 4_000m), ("Car", 4_000m)], timeline.Sessions.Select(session => (session.LoadId, session.Energy)));
        Assert.Equal(4_000m, timeline.GetChargingPower(0, 300));
        Assert.Equal(2_000m, timeline.GetChargingPower(1, 300));
        Assert.Equal(400m, GetBaseLoad(timeline, 300));
    }

    private static RecordedSources CreateSources(params RecordedCharger[] chargers) =>
        new([new("/Grid", false)], [], true, [], [.. chargers]);

    private static RecordedHouse CreateHouse(DateTimeOffset now) =>
        new RecordedHouse(Start, now).Record("/Grid", Start, 400m).Record(PowerPath, Start, 0m).RecordPluggedIn(PlugPath, Start, false);

    private static decimal GetBaseLoad(HouseTimeline timeline, int index)
    {
        Assert.True(timeline.TryGetStep(index, out var step));
        return step.BaseLoad;
    }
}
