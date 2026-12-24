using HomeBlaze.Energy.Simulation.Recording;
using HomeBlaze.Energy.Simulation.Recording.Sources;
using HomeBlaze.Energy.Tests.Testing;

namespace HomeBlaze.Energy.Tests.Simulation.Recording;

/// <summary>
/// A battery may report no power while it is idle.
/// </summary>
public class IdleBatteryTests
{
    private static readonly DateTimeOffset Start = new(2026, 6, 15, 0, 0, 0, TimeSpan.Zero);

    private static readonly RecordedSources Sources = new(
        [new("/Grid", false)], [], true, [new("Battery 1", "/Battery/Power", false, "/Battery/Level", 10m)], []);

    [Fact]
    public async Task WhenTheBatteryIsIdleForManyHours_ThenItsPowerIsZero()
    {
        // Arrange: no power from hour 1 to 21.
        var house = CreateHouse(Start.AddHours(30))
            .Record("/Battery/Power", Start.AddHours(1), null)
            .Record("/Battery/Power", Start.AddHours(21), -900m);

        // Act
        var timeline = await house.ReadAsync(Sources, Start, Start.AddHours(22));

        // Assert
        Assert.Equal(
            [.. Enumerable.Repeat((decimal?)500m, 120), .. Enumerable.Repeat((decimal?)0m, 2400), .. Enumerable.Repeat((decimal?)-900m, 120)],
            GetBatteryPowers(timeline));
    }

    [Theory]
    [InlineData(20)]
    [InlineData(24 * 5)]
    public async Task WhenTheRangeStartsWhileTheBatteryIsIdle_ThenItsPowerIsZero(int hours)
    {
        // Arrange: the power was last known long before the range.
        var house = CreateHouse(Start.AddHours(hours + 2)).Record("/Battery/Power", Start.AddHours(1), null);

        // Act
        var timeline = await house.ReadAsync(Sources, Start.AddHours(hours), Start.AddHours(hours + 1));

        // Assert
        Assert.Equal(Enumerable.Repeat((decimal?)0m, 120), GetBatteryPowers(timeline));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    [InlineData(150)]
    public async Task WhenAnIdleBatteryReportsAWrongLevelForAMoment_ThenItStaysIdleWhereverTheRangeStarts(int startMinute)
    {
        // Arrange: the wrong level is there from minute 90 to 92.
        var house = CreateHouse(Start.AddHours(5))
            .Record("/Battery/Power", Start.AddHours(1), null)
            .Record("/Battery/Level", Start.AddMinutes(90), 655.35m)
            .Record("/Battery/Level", Start.AddMinutes(92), 0.5m);

        // Act
        var timeline = await house.ReadAsync(Sources, Start.AddMinutes(startMinute), Start.AddMinutes(200));

        // Assert
        Assert.Equal(Enumerable.Repeat((decimal?)0m, 2 * (200 - 150)), GetBatteryPowers(timeline).TakeLast(2 * (200 - 150)));
    }

    [Fact]
    public async Task WhenTheLevelChangesWhileThePowerIsUnknown_ThenTheStepsAreMissingUntilThePowerIsKnown()
    {
        // Arrange: 0.01 is still idle, 0.02 is not, also after the level came back.
        var house = CreateHouse(Start.AddHours(10))
            .Record("/Battery/Power", Start.AddMinutes(1), null)
            .Record("/Battery/Level", Start.AddMinutes(2), 0.51m)
            .Record("/Battery/Level", Start.AddMinutes(3), 0.52m)
            .Record("/Battery/Level", Start.AddMinutes(4), 0.50m)
            .Record("/Battery/Power", Start.AddMinutes(5), 300m);

        // Act
        var timeline = await house.ReadAsync(Sources, Start, Start.AddMinutes(6));

        // Assert
        Assert.Equal([500m, 500m, 0m, 0m, 0m, 0m, null, null, null, null, 300m, 300m], GetBatteryPowers(timeline));
    }

    [Theory]
    [InlineData(25)]
    [InlineData(24 * 4)]
    public async Task WhenTheLevelChangedBeforeTheRange_ThenTheStepsAreMissing(int hours)
    {
        // Arrange: the level left 0.5 and came back before the range starts.
        var house = CreateHouse(Start.AddHours(hours + 2))
            .Record("/Battery/Power", Start.AddHours(1), null)
            .Record("/Battery/Level", Start.AddHours(2), 0.7m)
            .Record("/Battery/Level", Start.AddHours(3), 0.5m);

        // Act
        var timeline = await house.ReadAsync(Sources, Start.AddHours(hours), Start.AddHours(hours + 1));

        // Assert
        Assert.Equal(Enumerable.Repeat((decimal?)null, 120), GetBatteryPowers(timeline));
    }

    [Fact]
    public async Task WhenTheLevelIsUnknownAsWell_ThenTheStepsAreMissingUntilItIsKnownAgain()
    {
        // Arrange
        var house = CreateHouse(Start.AddHours(10))
            .Record("/Battery/Power", Start.AddMinutes(1), null)
            .Record("/Battery/Level", Start.AddMinutes(2), null)
            .Record("/Battery/Level", Start.AddMinutes(3), 0.5m);

        // Act
        var timeline = await house.ReadAsync(Sources, Start, Start.AddMinutes(4));

        // Assert
        Assert.Equal([500m, 500m, 0m, 0m, null, null, 0m, 0m], GetBatteryPowers(timeline));
    }

    [Fact]
    public async Task WhenThePowerWasNeverKnown_ThenTheStepsAreMissing()
    {
        // Arrange
        var house = new RecordedHouse(Start, Start.AddHours(10)).Record("/Grid", Start, 400m).Record("/Battery/Level", Start, 0.5m);

        // Act
        var timeline = await house.ReadAsync(Sources, Start.AddHours(1), Start.AddHours(2));

        // Assert
        Assert.Equal(Enumerable.Repeat((decimal?)null, 120), GetBatteryPowers(timeline));
    }

    [Fact]
    public async Task WhenOneOfTwoBatteriesIsIdle_ThenOnlyItsOwnLevelCounts()
    {
        // Arrange: the first one is idle, the second one discharges.
        var sources = new RecordedSources(
            [new("/Grid", false)], [], true, [Sources.Batteries[0], new("Battery 2", "/Other/Power", false, "/Other/Level", 10m)], []);
        var house = CreateHouse(Start.AddHours(10))
            .Record("/Battery/Power", Start.AddMinutes(1), null)
            .Record("/Other/Power", Start, 2_000m)
            .Record("/Other/Level", Start, 0.8m)
            .Record("/Other/Level", Start.AddMinutes(2), 0.6m);

        // Act
        var timeline = await house.ReadAsync(sources, Start, Start.AddMinutes(3));

        // Assert
        Assert.Equal([2_500m, 2_500m, 2_000m, 2_000m, 2_000m, 2_000m], GetBatteryPowers(timeline));
    }

    private static RecordedHouse CreateHouse(DateTimeOffset now) => new RecordedHouse(Start, now)
        .Record("/Grid", Start, 400m)
        .Record("/Battery/Power", Start, 500m)
        .Record("/Battery/Level", Start, 0.5m);

    private static decimal?[] GetBatteryPowers(HouseTimeline timeline) =>
        [.. Enumerable.Range(0, timeline.Count).Select(index => timeline.TryGetStep(index, out var step) ? step.BatteryPower : (decimal?)null)];
}
