using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Simulation.Recording;
using HomeBlaze.Energy.Simulation.Recording.Sources;
using HomeBlaze.Energy.Simulation.Recording.Steps;
using HomeBlaze.Energy.Tests.Testing;

namespace HomeBlaze.Energy.Tests.Simulation.Recording;

public class TimelineReaderTests
{
    private static readonly DateTimeOffset Start = new(2026, 6, 15, 0, 0, 0, TimeSpan.Zero);

    private static readonly RecordedBattery Battery = new("Battery 1", "/Battery/Power", false, "/Battery/Level", 10m);

    [Fact]
    public async Task WhenTwoGridMetersAreRecordedAndOneIsInverted_ThenTheyAreSummedWithTheirSigns()
    {
        // Arrange
        var sources = new RecordedSources([new("/Import", false), new("/Export", true)], [new("/Production", false)], true, [], []);
        var house = new RecordedHouse(Start, Start.AddHours(2))
            .Record("/Import", Start, 300m)
            .Record("/Export", Start, 2000m)
            .Record("/Production", Start, 2500m);

        // Act
        var timeline = await house.ReadAsync(sources, Start, Start.AddHours(1));

        // Assert
        Assert.Equal(120, timeline.Count);
        Assert.Equal(new RecordedStep(-1700m, 2500m, 0m, 0m, 800m), GetStep(timeline, 0));
        Assert.Equal(new RecordedStep(-1700m, 2500m, 0m, 0m, 800m), GetStep(timeline, 119));
    }

    [Theory]
    [InlineData(true, 4000, 5000, 1500)]   // The inverter shows PV and battery together: PV = 4000 + 1000.
    [InlineData(false, 4000, 4000, 500)]   // The battery has its own meter: its 1000 W of charging are no consumption.
    public async Task WhenTheBatteryCharges_ThenPvAndBaseLoadDependOnWhereItIsMetered(
        bool productionIncludesBattery, int production, int expectedPv, int expectedBaseLoad)
    {
        // Arrange
        var sources = new RecordedSources([new("/Grid", false)], [new("/Production", false)], productionIncludesBattery, [Battery], []);
        var house = new RecordedHouse(Start, Start.AddHours(2))
            .Record("/Grid", Start, -2500m)
            .Record("/Production", Start, production)
            .Record("/Battery/Power", Start, -1000m)
            .Record("/Battery/Level", Start, 0.5m);

        // Act
        var timeline = await house.ReadAsync(sources, Start, Start.AddMinutes(1));

        // Assert
        Assert.Equal(new RecordedStep(-2500m, expectedPv, -1000m, 0.5m, expectedBaseLoad), GetStep(timeline, 0));
    }

    [Fact]
    public async Task WhenTheInverterDrawsPowerAtNight_ThenThePvIsZeroAndTheDrawIsBaseLoad()
    {
        // Arrange
        var sources = new RecordedSources([new("/Grid", false)], [new("/Production", false)], true, [Battery], []);
        var house = new RecordedHouse(Start, Start.AddHours(1))
            .Record("/Grid", Start, 400m)
            .Record("/Production", Start, -20m)
            .Record("/Battery/Power", Start, 0m)
            .Record("/Battery/Level", Start, 0.1m);

        // Act
        var timeline = await house.ReadAsync(sources, Start, Start.AddMinutes(1));

        // Assert: the grid supplies 380 W to the house and 20 W to the inverter.
        Assert.Equal(new RecordedStep(400m, 0m, 0m, 0.1m, 400m), GetStep(timeline, 0));
        Assert.Equal(20m / 60m, timeline.GetNegativeEnergy().Pv, 12);
    }

    [Theory]
    [InlineData(false, 0, 5_000)]
    [InlineData(true, 1_000, 4_000)]
    public async Task WhenTheBatterySignIsWrongAndTheProductionIncludesTheBattery_ThenItShowsInTheNegativePvEnergy(
        bool isInverted, int expectedNegativePvEnergy, int expectedPvEnergy)
    {
        // Arrange: 1 h with 3 kW of PV that charge the battery with 2 kW, 1 h with 2 kW of PV only,
        // and 1 h at night that discharges the battery with 1 kW.
        var sources = new RecordedSources([new("/Grid", false)], [new("/Production", false)], true,
            [new("Battery 1", "/Battery/Power", isInverted, "/Battery/Level", 10m)], []);
        var house = new RecordedHouse(Start, Start.AddHours(4))
            .Record("/Grid", Start, 400m)
            .Record("/Battery/Level", Start, 0.5m)
            .Record("/Production", Start, 1_000m).Record("/Battery/Power", Start, -2_000m)
            .Record("/Production", Start.AddHours(1), 2_000m).Record("/Battery/Power", Start.AddHours(1), 0m)
            .Record("/Production", Start.AddHours(2), 1_000m).Record("/Battery/Power", Start.AddHours(2), 1_000m);

        // Act
        var timeline = await house.ReadAsync(sources, Start, Start.AddHours(3));

        // Assert: with the wrong sign the hours have -1, 2 and 2 kW. The base load does not show it.
        Assert.Equal(0m, timeline.GetNegativeEnergy().BaseLoad);
        Assert.Equal(expectedNegativePvEnergy, timeline.GetNegativeEnergy().Pv);
        Assert.Equal(expectedPvEnergy, Enumerable.Range(0, timeline.Count).Sum(index => GetStep(timeline, index).PvPower) / 120m);
    }

    [Fact]
    public async Task WhenSeveralChargersAreRecorded_ThenTheTimelineKnowsTheirOrder()
    {
        // Arrange
        var sources = new RecordedSources([new("/Grid", false)], [], true, [],
            [new("Second", "/B", "/B/Plug", TimeSpan.Zero), new("First", "/A", "/A/Plug", TimeSpan.Zero)]);

        // Act
        var timeline = await new RecordedHouse(Start, Start.AddHours(1)).ReadAsync(sources, Start, Start.AddMinutes(1));

        // Assert
        Assert.Equal(["Second", "First"], timeline.ChargerIds.ToArray());
    }

    [Fact]
    public async Task WhenAStepIsNotCovered_ThenItsNegativePvIsNotCounted()
    {
        // Arrange
        var sources = new RecordedSources([new("/Grid", false)], [new("/Production", false)], true, [], []);
        var house = new RecordedHouse(Start, Start.AddHours(4))
            .Record("/Production", Start, -60m)
            .Record("/Grid", Start, 400m)
            .Record("/Grid", Start.AddHours(1), null);

        // Act
        var timeline = await house.ReadAsync(sources, Start, Start.AddHours(2));

        // Assert
        Assert.Equal(60m, timeline.GetNegativeEnergy().Pv);
    }

    [Fact]
    public async Task WhenThereAreTwoBatteries_ThenPowersAreSummedAndLevelsAreWeightedByCapacity()
    {
        // Arrange
        var sources = new RecordedSources([new("/Grid", false)], [], false,
            [new("Battery 1", "/A/Power", false, "/A/Level", 15m), new("Battery 2", "/B/Power", true, "/B/Level", 5m)], []);
        var house = new RecordedHouse(Start, Start.AddHours(1))
            .Record("/Grid", Start, 0m)
            .Record("/A/Power", Start, 900m).Record("/A/Level", Start, 0.8m)
            .Record("/B/Power", Start, 200m).Record("/B/Level", Start, 0.4m);

        // Act
        var timeline = await house.ReadAsync(sources, Start, Start.AddMinutes(1));

        // Assert: (0.8 * 15 + 0.4 * 5) / 20 = 0.7
        Assert.Equal(new RecordedStep(0m, 0m, 700m, 0.7m, 700m), GetStep(timeline, 0));
    }

    [Fact]
    public async Task WhenAValueChangesWithinAStep_ThenTheStepHasTheTimeWeightedAverage()
    {
        // Arrange
        var sources = new RecordedSources([new("/Grid", false)], [], true, [], []);
        var house = new RecordedHouse(Start, Start.AddHours(1))
            .Record("/Grid", Start, 100m)
            .Record("/Grid", Start.AddSeconds(40), 400m);

        // Act
        var timeline = await house.ReadAsync(sources, Start, Start.AddSeconds(90));

        // Assert: 10 s with 100 W and 20 s with 400 W
        Assert.Equal([100m, 300m, 400m], Enumerable.Range(0, 3).Select(index => GetStep(timeline, index).GridPower));
    }

    [Theory]
    [InlineData("/Grid")]
    [InlineData("/Production")]
    [InlineData("/Battery/Level")]
    [InlineData("/Car/Power")]
    public async Task WhenOneSeriesHasAGap_ThenItsStepsAreNotCovered(string pathWithGap)
    {
        // Arrange
        var sources = new RecordedSources([new("/Grid", false)], [new("/Production", false)], true, [Battery],
            [new("Car", "/Car/Power", "/Car/IsPluggedIn", TimeSpan.Zero)]);
        var house = new RecordedHouse(Start, Start.AddHours(1)).RecordPluggedIn("/Car/IsPluggedIn", Start, true);
        foreach (var path in new[] { "/Grid", "/Production", "/Battery/Power", "/Battery/Level", "/Car/Power" })
        {
            house.Record(path, Start, 0.5m);
        }

        house.Record(pathWithGap, Start.AddMinutes(1), null).Record(pathWithGap, Start.AddMinutes(2), 0.5m);

        // Act
        var timeline = await house.ReadAsync(sources, Start, Start.AddMinutes(3));

        // Assert
        Assert.Equal([true, true, false, false, true, true], Enumerable.Range(0, 6).Select(index => timeline.TryGetStep(index, out _)));
        Assert.Throws<InvalidOperationException>(() => timeline.GetChargingPower(0, 2));
    }

    [Fact]
    public async Task WhenNothingWasRecordedForAWhile_ThenItsStepsAreNotCoveredAndLaterOnesNeedANewValue()
    {
        // Arrange: the recording stops after 1 min and starts again after 3 min, the first new value comes after 4 min.
        var sources = new RecordedSources([new("/Grid", false)], [], true, [], []);
        var before = new RecordedHouse(Start, Start.AddMinutes(1)).Record("/Grid", Start, 100m);
        var after = new RecordedHouse(Start.AddMinutes(3), Start.AddHours(1)).Record("/Grid", Start.AddMinutes(4), 200m);
        var reader = new TimelineReader(() => [before.Store, after.Store]);

        // Act
        var timeline = await reader.ReadAsync(sources, Start, Start.AddMinutes(5), RecordedHouse.Step, CancellationToken.None);

        // Assert
        Assert.Equal(
            [100m, 100m, null, null, null, null, null, null, 200m, 200m],
            Enumerable.Range(0, 10).Select(index => timeline.TryGetStep(index, out var step) ? step.GridPower : (decimal?)null));
    }

    [Theory]
    [InlineData(3, 29, 23)]
    [InlineData(10, 25, 25)]
    [InlineData(6, 15, 24)]
    public async Task WhenALocalDayIsRead_ThenItHasItsRealLength(int month, int day, int expectedHours)
    {
        // Arrange
        var timeZone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Zurich");
        var date = new DateTime(2026, month, day, 0, 0, 0, DateTimeKind.Unspecified);
        var from = new DateTimeOffset(date, timeZone.GetUtcOffset(date));
        var to = new DateTimeOffset(date.AddDays(1), timeZone.GetUtcOffset(date.AddDays(1)));
        var sources = new RecordedSources([new("/Grid", false)], [], true, [], []);
        var house = new RecordedHouse(from, to.AddHours(1)).Record("/Grid", from, 100m).Record("/Grid", to.AddHours(-1), 700m);

        // Act
        var timeline = await house.ReadAsync(sources, from, to);

        // Assert
        Assert.Equal(expectedHours * 120, timeline.Count);
        Assert.All(Enumerable.Range(0, timeline.Count), index => Assert.True(timeline.TryGetStep(index, out _)));
        Assert.Equal(100m, GetStep(timeline, (expectedHours - 1) * 120 - 1).GridPower);
        Assert.Equal(700m, GetStep(timeline, (expectedHours - 1) * 120).GridPower);
    }

    [Fact]
    public async Task WhenManyDaysAreRead_ThenNoQueryIsLongerThanADayOrReachesThePointLimit()
    {
        // Arrange
        var sources = CreateSourcesWithCar();
        var house = new RecordedHouse(Start, Start.AddDays(11)).Record("/Grid", Start, 100m).Record("/Car/Power", Start, 0m);
        var store = new ObservedHistoryStore(house.Store);
        var reader = new TimelineReader(() => [store]);

        // Act
        var timeline = await reader.ReadAsync(sources, Start, Start.AddDays(10), TimeSpan.FromSeconds(5), CancellationToken.None);

        // Assert
        Assert.Equal(172_800, timeline.Count);
        Assert.Equal(100m, GetStep(timeline, 172_799).GridPower);
        Assert.All(store.Queries, query =>
        {
            Assert.True(query.To - query.From <= TimeSpan.FromDays(1));
            Assert.True((query.To - query.From) / TimeSpan.FromSeconds(5) <= 10_000);
        });
    }

    [Fact]
    public async Task WhenAResultIsTruncated_ThenReadingThrows()
    {
        // Arrange
        var house = new RecordedHouse(Start, Start.AddDays(1)).Record("/Grid", Start, 100m);
        var reader = new TimelineReader(() => [new ObservedHistoryStore(house.Store) { IsTruncating = true }]);
        var sources = new RecordedSources([new("/Grid", false)], [], true, [], []);

        // Act
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => reader.ReadAsync(sources, Start, Start.AddHours(1), RecordedHouse.Step, CancellationToken.None));

        // Assert
        Assert.Contains("/Grid", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0, 0, 30)]      // empty range
    [InlineData(60, 0, 30)]     // end before start
    [InlineData(10, 60, 30)]    // start within a step
    [InlineData(0, 70, 30)]     // end within a step
    [InlineData(0, 60, 0)]      // no step
    public async Task WhenTheRangeIsNotMadeOfWholeSteps_ThenReadingThrows(int from, int to, int step)
    {
        // Arrange
        var reader = new TimelineReader(() => [new RecordedHouse(Start, Start.AddHours(1)).Store]);

        // Act & Assert
        await Assert.ThrowsAnyAsync<ArgumentException>(() => reader.ReadAsync(
            CreateSourcesWithCar(), Start.AddSeconds(from), Start.AddSeconds(to), TimeSpan.FromSeconds(step), CancellationToken.None));
    }

    [Fact]
    public async Task WhenReadingIsCanceled_ThenItStops()
    {
        // Arrange
        var reader = new TimelineReader(() => [new RecordedHouse(Start, Start.AddHours(1)).Store]);

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reader.ReadAsync(
            CreateSourcesWithCar(), Start, Start.AddHours(1), RecordedHouse.Step, new CancellationToken(true)));
    }

    [Fact]
    public void WhenTheSourcesAreInvalid_ThenTheyThrow()
    {
        // Arrange
        var charger = new RecordedCharger("Car", "/Car/Power", "/Car/IsPluggedIn", TimeSpan.FromMinutes(2));

        // Act & Assert
        Assert.Throws<ArgumentException>(() => new RecordedSources([], [], true, [], []));
        Assert.Throws<ArgumentException>(() => new RecordedSources([new("/Grid", false)], [], true, [], [charger, charger]));
        Assert.Throws<ArgumentException>(() => new RecordedSources([new("/Grid", false)], default, true, [], []));
        Assert.Throws<ArgumentOutOfRangeException>(() => new RecordedBattery("Battery 1", "/Power", false, "/Level", 0m));
        Assert.Throws<ArgumentOutOfRangeException>(() => new RecordedCharger("Car", "/Power", "/IsPluggedIn", TimeSpan.FromSeconds(-1)));
    }

    [Theory]
    [InlineData(1.06, 30)]
    [InlineData(-0.06, 30)]
    [InlineData(655.35, 0)]  // at the start of the period
    [InlineData(655.35, 59)] // at its end
    public async Task WhenABatteryReportsAWrongLevelForAMoment_ThenOnlyItsStepsAreMissing(double level, int minute)
    {
        // Arrange
        var house = RecordBattery(0.5m)
            .Record("/Battery/Level", Start.AddMinutes(minute), (decimal)level).Record("/Battery/Level", Start.AddMinutes(minute + 1), 0.5m);

        // Act
        var timeline = await ReadHourAsync(house);

        // Assert
        var missing = Enumerable.Range(0, timeline.Count).Where(index => !timeline.TryGetStep(index, out _));
        Assert.Equal([2 * minute, 2 * minute + 1], missing);
        Assert.Equal([("/Battery/Level", 2)], timeline.MissingValues.Count(start: 0));
    }

    [Fact]
    public async Task WhenMoreThanHalfOfAnHourOfLevelsIsNoShare_ThenTheReadNamesTheBatteryAndThePath()
    {
        // Act
        var exception = await Assert.ThrowsAsync<EnergyConfigurationException>(() => ReadLevelsAsync(minutes: 29.5, minutesInPercent: 30.5));

        // Assert
        Assert.Equal("Battery 1: the recorded level of '/Battery/Level' is 55. It must be from 0 to 1, such as 0.55 for 55 %.", exception.Message);
    }

    [Theory]
    [InlineData(30, 30)]  // no more than half
    [InlineData(0, 59.5)] // less than an hour is known
    public async Task WhenTooFewLevelsAreNoShare_ThenTheyAreMissing(double minutes, double minutesInPercent)
    {
        // Act
        var timeline = await ReadLevelsAsync(minutes, minutesInPercent);

        // Assert
        Assert.Equal(Enumerable.Range(0, (int)(2 * minutes)), Enumerable.Range(0, timeline.Count).Where(index => timeline.TryGetStep(index, out _)));
    }

    [Theory]
    [InlineData(1.04)]
    [InlineData(-0.04)]
    public async Task WhenABatteryLevelIsSlightlyOutside_ThenItIsRead(double level)
    {
        // Arrange: batteries report this while they calibrate.
        var sources = new RecordedSources([new("/Grid", false)], [], true, [Battery], []);

        // Act
        var timeline = await RecordBattery((decimal)level).ReadAsync(sources, Start, Start.AddMinutes(1));

        // Assert
        Assert.Equal((decimal)level, GetStep(timeline, 0).BatteryLevel);
    }

    private static RecordedHouse RecordBattery(decimal level) => new RecordedHouse(Start, Start.AddHours(2))
        .Record("/Grid", Start, 400m)
        .Record("/Battery/Power", Start, 0m)
        .Record("/Battery/Level", Start, level);

    // Reads 90 min with a right level, then one in percent, then none.
    private static Task<HouseTimeline> ReadLevelsAsync(double minutes, double minutesInPercent)
    {
        var house = RecordBattery(0.5m)
            .Record("/Battery/Level", Start.AddMinutes(minutes), 55m)
            .Record("/Battery/Level", Start.AddMinutes(minutes + minutesInPercent), null);
        return house.ReadAsync(CreateSourcesWithBattery(), Start, Start.AddMinutes(90));
    }

    private static RecordedSources CreateSourcesWithBattery() => new([new("/Grid", false)], [], true, [Battery], []);

    private static Task<HouseTimeline> ReadHourAsync(RecordedHouse house) =>
        house.ReadAsync(CreateSourcesWithBattery(), Start, Start.AddHours(1));

    private static RecordedSources CreateSourcesWithCar() =>
        new([new("/Grid", false)], [], true, [], [new("Car", "/Car/Power", "/Car/IsPluggedIn", TimeSpan.FromMinutes(2))]);

    private static RecordedStep GetStep(HouseTimeline timeline, int index)
    {
        Assert.True(timeline.TryGetStep(index, out var step));
        return step;
    }
}
