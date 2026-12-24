using HomeBlaze.Energy.Simulation.Recording;
using HomeBlaze.Energy.Simulation.Recording.Sources;
using HomeBlaze.Energy.Tests.Testing;

namespace HomeBlaze.Energy.Tests.Simulation.Recording;

public class BaseLoadTests
{
    private static readonly DateTimeOffset Start = new(2026, 6, 15, 0, 0, 0, TimeSpan.Zero);

    private static readonly RecordedSources Sources = new([new("/Grid", false)], [], true, [],
        [new("Car", "/Car/Power", "/Car/IsPluggedIn", TimeSpan.FromMinutes(2))]);

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0, 45)]
    [InlineData(0, 90)]
    [InlineData(0, 120)]
    [InlineData(10, 120)]
    [InlineData(17, 101)]
    [InlineData(0, 91)]     // reported in the first second of a step, the part of the step before it is below 500 W
    [InlineData(0, 119)]    // reported in the last second of a step
    public async Task WhenTheChargerReportsAStartAndAStopLate_ThenTheBaseLoadStaysFlat(int offset, int delay)
    {
        // Arrange: the car draws 11 kW from minute 10 to minute 30, at any point within a step.
        var chargingFrom = Start.AddMinutes(10).AddSeconds(offset);
        var chargingTo = Start.AddMinutes(30).AddSeconds(offset);
        var house = new RecordedHouse(Start, Start.AddHours(2))
            .RecordPluggedIn("/Car/IsPluggedIn", Start, true)
            .Record("/Car/Power", Start, 0m)
            .Record("/Grid", Start, 400m)
            .Record("/Grid", chargingFrom, 11_400m)
            .Record("/Car/Power", chargingFrom.AddSeconds(delay), 11_000m)
            .Record("/Grid", chargingTo, 400m)
            .Record("/Car/Power", chargingTo.AddSeconds(delay), 0m);

        // Act
        var timeline = await house.ReadAsync(Sources, Start, Start.AddHours(1));

        // Assert
        Assert.Equal(Enumerable.Repeat((decimal?)400m, 120), GetBaseLoads(timeline));
        Assert.Equal(0m, timeline.GetNegativeEnergy().BaseLoad);
    }

    [Fact]
    public async Task WhenTheCarStopsSoonAfterItStarted_ThenTheBaseLoadStaysFlat()
    {
        // Arrange: 90 s of charging, both reported 60 s late, so the windows of both changes overlap.
        var house = new RecordedHouse(Start, Start.AddHours(2))
            .RecordPluggedIn("/Car/IsPluggedIn", Start, true)
            .Record("/Car/Power", Start, 0m)
            .Record("/Grid", Start, 400m)
            .Record("/Grid", Start.AddMinutes(10), 11_400m)
            .Record("/Car/Power", Start.AddMinutes(11), 11_000m)
            .Record("/Grid", Start.AddMinutes(11.5), 400m)
            .Record("/Car/Power", Start.AddMinutes(12.5), 0m);

        // Act
        var timeline = await house.ReadAsync(Sources, Start, Start.AddHours(1));

        // Assert
        Assert.Equal(Enumerable.Repeat((decimal?)400m, 120), GetBaseLoads(timeline));
    }

    [Fact]
    public async Task WhenTheBaseLoadChangesShortlyBeforeTheChargingPower_ThenItIsHeldOnlyWithinTheDelay()
    {
        // Arrange
        var house = new RecordedHouse(Start, Start.AddHours(2))
            .RecordPluggedIn("/Car/IsPluggedIn", Start, true)
            .Record("/Car/Power", Start, 0m)
            .Record("/Grid", Start, 400m)
            .Record("/Grid", Start.AddMinutes(8), 900m)
            .Record("/Grid", Start.AddMinutes(9), 1_000m)
            .Record("/Grid", Start.AddMinutes(10), 12_000m)
            .Record("/Car/Power", Start.AddMinutes(10), 11_000m);

        // Act
        var timeline = await house.ReadAsync(Sources, Start, Start.AddMinutes(11));

        // Assert: the window is minute 8 to 10 and the step of the change, the step before it has 400 W.
        Assert.Equal([.. Enumerable.Repeat((decimal?)400m, 21), 1_000m], GetBaseLoads(timeline));
    }

    [Fact]
    public async Task WhenTheChargingPowerChangesByLessThan500Watts_ThenTheBaseLoadIsAsMeasured()
    {
        // Arrange
        var house = new RecordedHouse(Start.AddHours(-1), Start.AddHours(2))
            .RecordPluggedIn("/Car/IsPluggedIn", Start.AddHours(-1), true)
            .Record("/Car/Power", Start.AddHours(-1), 4_000m)
            .Record("/Grid", Start.AddHours(-1), 4_400m)
            .Record("/Grid", Start.AddMinutes(10), 4_800m)
            .Record("/Car/Power", Start.AddMinutes(11), 4_400m);

        // Act
        var timeline = await house.ReadAsync(Sources, Start, Start.AddMinutes(12));

        // Assert
        Assert.Equal(
            [.. Enumerable.Repeat((decimal?)400m, 20), 800m, 800m, 400m, 400m],
            GetBaseLoads(timeline));
    }

    [Fact]
    public async Task WhenTheChargingPowerChangesAllTheTime_ThenTheBaseLoadIsNotHeldForever()
    {
        // Arrange: the charging power changes every minute for an hour, meanwhile the base load rises from 400 to 1400 W.
        var house = new RecordedHouse(Start.AddHours(-1), Start.AddHours(3))
            .RecordPluggedIn("/Car/IsPluggedIn", Start.AddHours(-1), true)
            .Record("/Car/Power", Start.AddHours(-1), 4_000m)
            .Record("/Grid", Start.AddHours(-1), 4_400m);
        for (var minute = 10; minute < 70; minute++)
        {
            var power = minute % 2 == 0 ? 5_000m : 4_000m;
            house.Record("/Car/Power", Start.AddMinutes(minute), power).Record("/Grid", Start.AddMinutes(minute), power + 1_400m);
        }

        // Act
        var timeline = await house.ReadAsync(Sources, Start, Start.AddHours(1));

        // Assert: the last value before the changes is from minute 8 and holds for five times the delay, 10 min.
        Assert.Equal(
            [.. Enumerable.Repeat((decimal?)400m, 36), .. Enumerable.Repeat((decimal?)1_400m, 84)],
            GetBaseLoads(timeline));
    }

    [Fact]
    public async Task WhenTheChargingPowerChangesRightAfterAGap_ThenTheStepsBeforeTheChangeAreNotCovered()
    {
        // Arrange: the car starts during a gap of the grid meter and the charger reports it 1 min after the gap.
        var house = new RecordedHouse(Start, Start.AddHours(2))
            .RecordPluggedIn("/Car/IsPluggedIn", Start, true)
            .Record("/Car/Power", Start, 0m)
            .Record("/Grid", Start, 400m)
            .Record("/Grid", Start.AddMinutes(5), null)
            .Record("/Grid", Start.AddMinutes(20), 11_400m)
            .Record("/Car/Power", Start.AddMinutes(21), 11_000m);

        // Act
        var timeline = await house.ReadAsync(Sources, Start, Start.AddMinutes(23));

        // Assert: the two steps after the gap and the one of the change could contain the car.
        Assert.Equal(
            [.. Enumerable.Repeat((decimal?)400m, 10), .. Enumerable.Repeat((decimal?)null, 33), 400m, 400m, 400m],
            GetBaseLoads(timeline));
    }

    [Fact]
    public async Task WhenTheRecordingStartsRightBeforeAChange_ThenTheStepsBeforeTheChangeAreNotCovered()
    {
        // Arrange
        var house = new RecordedHouse(Start, Start.AddHours(2))
            .RecordPluggedIn("/Car/IsPluggedIn", Start, true)
            .Record("/Car/Power", Start, 0m)
            .Record("/Grid", Start, 11_400m)
            .Record("/Car/Power", Start.AddMinutes(1), 11_000m);

        // Act
        var timeline = await house.ReadAsync(Sources, Start, Start.AddMinutes(2));

        // Assert
        Assert.Equal([null, null, null, 400m], GetBaseLoads(timeline));
    }

    [Fact]
    public async Task WhenTheGridMeterHasTheWrongSign_ThenTheBaseLoadIsZeroAndTheRestIsCounted()
    {
        // Arrange
        var sources = new RecordedSources([new("/Grid", true)], [], true, [], []);
        var house = new RecordedHouse(Start, Start.AddHours(2)).Record("/Grid", Start, 400m);

        // Act
        var timeline = await house.ReadAsync(sources, Start, Start.AddMinutes(30));

        // Assert
        Assert.Equal(Enumerable.Repeat((decimal?)0m, 60), GetBaseLoads(timeline));
        Assert.Equal(200m, timeline.GetNegativeEnergy().BaseLoad);
    }

    [Fact]
    public async Task WhenTheChargerIsOfflineAndNothingIsPluggedIn_ThenTheChargingPowerIsZero()
    {
        // Arrange
        var house = new RecordedHouse(Start, Start.AddHours(5))
            .RecordPluggedIn("/Car/IsPluggedIn", Start, false)
            .Record("/Car/Power", Start, 0m)
            .Record("/Grid", Start, 400m)
            .RecordPluggedIn("/Car/IsPluggedIn", Start.AddMinutes(10), null)
            .Record("/Car/Power", Start.AddMinutes(10), null);

        // Act
        var timeline = await house.ReadAsync(Sources, Start.AddHours(3), Start.AddHours(4));

        // Assert
        Assert.Equal(Enumerable.Repeat((decimal?)400m, 120), GetBaseLoads(timeline));
        Assert.Equal(0m, timeline.GetChargingPower(0, 0));
    }

    [Fact]
    public async Task WhenTheChargerIsOfflineWhileACarIsPluggedIn_ThenTheStepsAreNotCovered()
    {
        // Arrange: the charger goes offline within a step, after it reported the plug in.
        var house = new RecordedHouse(Start, Start.AddHours(5))
            .RecordPluggedIn("/Car/IsPluggedIn", Start, true)
            .Record("/Car/Power", Start, 0m)
            .Record("/Grid", Start, 400m)
            .RecordPluggedIn("/Car/IsPluggedIn", Start.AddMinutes(10), null)
            .Record("/Car/Power", Start.AddMinutes(10), null);

        // Act
        var timeline = await house.ReadAsync(Sources, Start.AddHours(3), Start.AddHours(4));

        // Assert
        Assert.Equal(Enumerable.Repeat((decimal?)null, 120), GetBaseLoads(timeline));
    }

    private static decimal?[] GetBaseLoads(HouseTimeline timeline) =>
        [.. Enumerable.Range(0, timeline.Count).Select(index => timeline.TryGetStep(index, out var step) ? step.BaseLoad : (decimal?)null)];
}
