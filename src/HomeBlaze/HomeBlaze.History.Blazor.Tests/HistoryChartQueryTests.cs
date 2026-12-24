using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.History.Abstractions;
using HomeBlaze.History.Blazor;
using Xunit;

namespace HomeBlaze.History.Blazor.Tests;

public class HistoryChartQueryTests
{
    private static readonly DateTimeOffset Origin = new(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);

    private static DateTimeOffset At(double minutes) => Origin.AddMinutes(minutes);

    private static TestHistoryStore CreateStore() => new(new HistoryCoverage(At(-60), At(120)));

    // Day buckets in Zurich and the start of 1 June 2026 there.
    private static (HistoryBucket Bucket, DateTimeOffset Day) ZurichDays()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Zurich");
        return (HistoryBucket.Calendar(HistoryCalendarUnit.Day, zone), BucketAlignment.LocalTimeToInstant(new DateTime(2026, 6, 1), zone));
    }

    [Fact]
    public async Task WhenACountBucketIsOnlyPartlyCovered_ThenTheLineLeavesAGapThere()
    {
        // Arrange - coverage starts at minute 5, so the first ten-minute bucket is covered only in part.
        var store = new TestHistoryStore(new HistoryCoverage(At(5), At(120)))
            .Add("/door/Openings", At(0), 3)
            .Add("/door/Openings", At(10), 4)
            .Add("/door/Openings", At(20), 5);
        var request = new HistoryChartSeriesRequest("/door/Openings", "Openings", typeof(int), IsBand: false, HistoryAggregations.Count);

        // Act
        var result = await HistoryChartQuery.QueryAsync(
            [store], [request], At(0), At(30), TimeSpan.FromMinutes(10), isBars: false, CancellationToken.None);

        // Assert - the partial bucket would draw a too-low count, so it is a gap like a bucket without coverage.
        var drawn = Assert.Single(result.Data.Lines).Runs.SelectMany(run => run).Select(point => point.Timestamp);
        Assert.Equal([At(10), At(20)], drawn);
    }

    [Fact]
    public async Task WhenCoverageStartsBetweenTheOldestBucketStartAndTheWindowStart_ThenThatCountIsAGap()
    {
        // Arrange - the store started at 10:10 and the window starts at 10:23, so the 10:00 bucket counts only from 10:10.
        var store = new TestHistoryStore(new HistoryCoverage(At(610), At(780)))
            .Add("/door/Openings", At(600), 3)
            .Add("/door/Openings", At(660), 2)
            .Add("/door/Openings", At(720), 1);
        var request = new HistoryChartSeriesRequest("/door/Openings", "Openings", typeof(int), IsBand: false, HistoryAggregations.Count);

        // Act
        var result = await HistoryChartQuery.QueryAsync(
            [store], [request], At(623), At(743), TimeSpan.FromHours(1), isBars: false, CancellationToken.None);

        // Assert
        var drawn = Assert.Single(result.Data.Lines).Runs.SelectMany(run => run).Select(point => point.Timestamp);
        Assert.Equal([At(660), At(720)], drawn);
    }

    [Fact]
    public async Task WhenSeriesUseTwoAggregations_ThenEachIsQueriedWithItsOwnAndTheResultKeepsTheRequestOrder()
    {
        // Arrange
        var store = CreateStore();
        HistoryChartSeriesRequest[] requests =
        [
            new("/pump/CurrentSpeed", "Pump", typeof(int), IsBand: false, HistoryAggregations.TimeWeightedAverage),
            new("/pump/Status", "Status", typeof(bool), IsBand: true, HistoryAggregations.Last),
            new("/fan/CurrentSpeed", "Fan", typeof(int), IsBand: false, HistoryAggregations.TimeWeightedAverage)
        ];

        // Act
        var result = await HistoryChartQuery.QueryAsync([store], requests, At(0), At(60), bucket: null, isBars: false, CancellationToken.None);

        // Assert
        var received = store.ReceivedQueries
            .Select(query => (query.PropertyPath, query.Aggregation))
            .OrderBy(entry => entry.PropertyPath, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(
            [
                ("/fan/CurrentSpeed", HistoryAggregations.TimeWeightedAverage),
                ("/pump/CurrentSpeed", HistoryAggregations.TimeWeightedAverage),
                ("/pump/Status", HistoryAggregations.Last)
            ],
            received);
        Assert.Equal(
            ["/pump/CurrentSpeed", "/pump/Status", "/fan/CurrentSpeed"],
            result.Series.Select(series => series.PropertyPath));
    }

    [Fact]
    public async Task WhenABandIsQueriedRaw_ThenTheValueHeldBeforeTheWindowStartsIt()
    {
        // Arrange
        var store = CreateStore()
            .Add("/pump/IsOn", At(-10), 1)
            .Add("/pump/IsOn", At(30), 0);
        var request = new HistoryChartSeriesRequest("/pump/IsOn", "On", typeof(bool), IsBand: true, HistoryAggregations.Last);

        // Act
        var result = await HistoryChartQuery.QueryAsync([store], [request], At(0), At(60), bucket: null, isBars: false, CancellationToken.None);

        // Assert
        var band = Assert.Single(result.Data.Bands);
        Assert.Equal(["Yes", "No"], band.Segments.Select(segment => segment.Label));
        Assert.Equal(At(30), band.Segments[1].Start);
        Assert.StartsWith("linear-gradient(to right, #2979FF 0%", band.Background);
        Assert.Empty(result.Data.Lines);
        Assert.Equal(
            [new HistoryChartLegendEntry("Yes", "#2979FF"), new HistoryChartLegendEntry("No", "#9E9E9E")],
            band.Legend);
    }

    [Fact]
    public async Task WhenALineAsksForTheValueAtStart_ThenTheResultCarriesItOnlyForThatLine()
    {
        // Arrange
        var store = CreateStore()
            .Add("/pump/CurrentSpeed", At(-10), 100)
            .Add("/fan/CurrentSpeed", At(-10), 50);
        HistoryChartSeriesRequest[] requests =
        [
            new("/pump/CurrentSpeed", "Pump", typeof(int), IsBand: false, HistoryAggregations.Last, IncludeValueAtStart: true),
            new("/fan/CurrentSpeed", "Fan", typeof(int), IsBand: false, HistoryAggregations.Last)
        ];

        // Act
        var result = await HistoryChartQuery.QueryAsync([store], requests, At(0), At(60), bucket: null, isBars: false, CancellationToken.None);

        // Assert
        Assert.Equal(2, result.ValuesAtStart.Count);
        Assert.Equal(100, result.ValuesAtStart[0]?.Number);
        Assert.Null(result.ValuesAtStart[1]);
    }

    [Fact]
    public async Task WhenLinesHaveNumbers_ThenEachGetsItsRunsAndItsColor()
    {
        // Arrange
        var store = CreateStore()
            .Add("/pump/CurrentSpeed", At(10), 100)
            .Add("/pump/CurrentSpeed", At(20), 200)
            .Add("/fan/CurrentSpeed", At(15), 50);
        HistoryChartSeriesRequest[] requests =
        [
            new("/pump/CurrentSpeed", "Pump", typeof(int), IsBand: false, HistoryAggregations.Last),
            new("/fan/CurrentSpeed", "Fan", typeof(int), IsBand: false, HistoryAggregations.Last, Color: "#123456")
        ];

        // Act
        var result = await HistoryChartQuery.QueryAsync([store], requests, At(0), At(60), bucket: null, isBars: false, CancellationToken.None);

        // Assert
        Assert.Equal(2, result.Data.Lines.Count);
        var pump = result.Data.Lines[0];
        Assert.Equal("Pump", pump.Label);
        Assert.Equal("#2979FF", pump.Color);
        Assert.Equal([100d, 200d], Assert.Single(pump.Runs).Select(point => point.Number!.Value));
        var fan = result.Data.Lines[1];
        Assert.Equal("#123456", fan.Color);
        Assert.Equal(2, Assert.Single(fan.Runs).Count);
        Assert.False(result.Data.IsEmpty);
        Assert.False(result.IsTruncated);
    }

    [Fact]
    public async Task WhenEveryLineIsDelta_ThenTheChartIsBarsAndEachLineHasOneRunOfItsBuckets()
    {
        // Arrange - the store answers with what a bucketed query of the days returns, a gap on the second day.
        var (bucket, day) = ZurichDays();
        var store = new TestHistoryStore(new HistoryCoverage(day, day.AddDays(3)))
            .Add("/meter/Imported", day, 12_000)
            .Add("/meter/Imported", day.AddDays(1), null)
            .Add("/meter/Imported", day.AddDays(2), 9_500)
            .Add("/meter/Exported", day.AddDays(2), 4_000);
        HistoryChartSeriesRequest[] requests =
        [
            new("/meter/Imported", "Imported", typeof(double), IsBand: false, HistoryAggregations.Delta, Unit: StateUnit.WattHour),
            new("/meter/Exported", "Exported", typeof(double), IsBand: false, HistoryAggregations.Delta, Unit: StateUnit.WattHour)
        ];

        // Act
        var result = await HistoryChartQuery.QueryAsync([store], requests, day, day.AddDays(3), bucket, isBars: true, CancellationToken.None);

        // Assert
        Assert.True(result.Data.IsBars);
        Assert.Equal(bucket, result.Data.Bucket);
        Assert.All(store.ReceivedQueries, query => Assert.Equal(bucket, query.Bucket));
        var imported = result.Data.Lines[0];
        Assert.Equal(StateUnit.WattHour, imported.Unit);
        Assert.Equal([day, day.AddDays(2)], Assert.Single(imported.Runs).Select(point => point.Timestamp));

        // A single bucket is not widened, which would draw a second bar.
        Assert.Equal(day.AddDays(2), Assert.Single(Assert.Single(result.Data.Lines[1].Runs)).Timestamp);
    }

    [Fact]
    public async Task WhenIntegralOfPowerAndDeltaOfACounterAreCharted_ThenTheChartIsBarsInWattHours()
    {
        // Arrange
        var (bucket, day) = ZurichDays();
        var store = new TestHistoryStore(new HistoryCoverage(day, day.AddDays(1)))
            .Add("/grid/ImportPower", new HistoryIntegralPoint(day, 8_000, TimeSpan.FromDays(1)))
            .Add("/solar/TotalProducedEnergy", day, 12_000);
        HistoryChartSeriesRequest[] requests =
        [
            new("/grid/ImportPower", "Import", typeof(double), IsBand: false, HistoryAggregations.Integral, Unit: StateUnit.Watt),
            new("/solar/TotalProducedEnergy", "Solar", typeof(double), IsBand: false, HistoryAggregations.Delta, Unit: StateUnit.WattHour)
        ];

        // Act
        var result = await HistoryChartQuery.QueryAsync([store], requests, day, day.AddDays(1), bucket, isBars: true, CancellationToken.None);

        // Assert
        Assert.True(result.Data.IsBars);
        Assert.Equal([StateUnit.WattHour, StateUnit.WattHour], result.Data.Lines.Select(line => line.Unit));
        Assert.Equal(8_000, Assert.Single(Assert.Single(result.Data.Lines[0].Runs)).Number);
    }

    [Fact]
    public async Task WhenIntegralDaysAreKnownForPartOfTheDay_ThenOnlyThoseKnownForAtLeast99PercentAreDrawn()
    {
        // Arrange - every day is recorded; a 12 s restart leaves the first known for 99.99 %, a meter offline for three
        // hours leaves the second known for 87.5 %.
        var (bucket, day) = ZurichDays();
        var store = new TestHistoryStore(new HistoryCoverage(day, day.AddDays(3)))
            .Add("/grid/ImportPower", new HistoryIntegralPoint(day, 9_000, TimeSpan.FromDays(1) - TimeSpan.FromSeconds(12)))
            .Add("/grid/ImportPower", new HistoryIntegralPoint(day.AddDays(1), 7_000, TimeSpan.FromHours(21)))
            .Add("/grid/ImportPower", new HistoryIntegralPoint(day.AddDays(2), 8_000, TimeSpan.FromDays(1)));
        var request = new HistoryChartSeriesRequest(
            "/grid/ImportPower", "Import", typeof(double), IsBand: false, HistoryAggregations.Integral, Unit: StateUnit.Watt);

        // Act
        var result = await HistoryChartQuery.QueryAsync([store], [request], day, day.AddDays(3), bucket, isBars: true, CancellationToken.None);

        // Assert
        var line = Assert.Single(result.Data.Lines);
        Assert.Equal([day, day.AddDays(2)], Assert.Single(line.Runs).Select(point => point.Timestamp));
        Assert.NotNull(line.PartialShares);
        Assert.Equal(1 - 12d / 86_400, line.PartialShares[day], 9);
        Assert.Single(line.PartialShares);
    }

    [Fact]
    public async Task WhenALineIsNegated_ThenItIsDrawnWithTheOppositeSignAndKeepsItsRecordedPoints()
    {
        // Arrange
        var store = CreateStore().Add("/meter/Exported", At(0), 4_000);
        HistoryChartSeriesRequest[] requests =
        [
            new("/meter/Exported", "Exported", typeof(double), IsBand: false, HistoryAggregations.Delta, IsNegated: true),
            new("/meter/Exported", "Plain", typeof(double), IsBand: false, HistoryAggregations.Delta)
        ];

        // Act
        var result = await HistoryChartQuery.QueryAsync([store], requests, At(0), At(60), TimeSpan.FromHours(1), isBars: true, CancellationToken.None);

        // Assert
        var negated = result.Data.Lines[0];
        Assert.True(negated.IsNegated);
        Assert.Equal(-1, negated.Sign);
        Assert.Equal(4_000, Assert.Single(Assert.Single(negated.Runs)).Number);
        Assert.Equal(1, result.Data.Lines[1].Sign);
    }

    [Fact]
    public async Task WhenEveryLineIsDeltaButTheChartIsNoBars_ThenTheLinesAreSplitIntoGapRuns()
    {
        // Arrange
        var (bucket, day) = ZurichDays();
        var store = new TestHistoryStore(new HistoryCoverage(day, day.AddDays(3)))
            .Add("/meter/Imported", day, 12_000)
            .Add("/meter/Imported", day.AddDays(1), null)
            .Add("/meter/Imported", day.AddDays(2), 9_500);
        var request = new HistoryChartSeriesRequest(
            "/meter/Imported", "Imported", typeof(double), IsBand: false, HistoryAggregations.Delta, Unit: StateUnit.WattHour);

        // Act
        var result = await HistoryChartQuery.QueryAsync([store], [request], day, day.AddDays(3), bucket, isBars: false, CancellationToken.None);

        // Assert
        Assert.False(result.Data.IsBars);
        Assert.Equal(2, Assert.Single(result.Data.Lines).Runs.Count);
    }

    [Fact]
    public async Task WhenABarKindGetsAnAggregationThatIsNoTotal_ThenItIsALoadError()
    {
        // Arrange
        var store = CreateStore().Add("/pump/CurrentSpeed", At(10), 100);
        var request = new HistoryChartSeriesRequest("/pump/CurrentSpeed", "Pump", typeof(int), IsBand: false, HistoryAggregations.Last);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => HistoryChartQuery.QueryAsync([store], [request], At(0), At(60), TimeSpan.FromMinutes(10), isBars: true, CancellationToken.None));
        Assert.Equal("Last of 'Pump' is no total per bucket, which bars need: use Kind=Line", exception.Message);
    }

    [Fact]
    public async Task WhenOneLineIsNotDelta_ThenTheChartDrawsLines()
    {
        // Arrange
        var store = CreateStore().Add("/meter/Imported", At(0), 1).Add("/meter/Imported", At(60), 2);
        HistoryChartSeriesRequest[] requests =
        [
            new("/meter/Imported", "Increase", typeof(double), IsBand: false, HistoryAggregations.Delta),
            new("/meter/Imported", "Reading", typeof(double), IsBand: false, HistoryAggregations.Maximum)
        ];

        // Act
        var result = await HistoryChartQuery.QueryAsync([store], requests, At(0), At(120), TimeSpan.FromHours(1), isBars: false, CancellationToken.None);

        // Assert
        Assert.False(result.Data.IsBars);
    }

    [Fact]
    public async Task WhenDeltaIsQueriedRaw_ThenTheChartDrawsLines()
    {
        // Arrange
        var store = CreateStore().Add("/meter/Imported", At(0), 1);
        var request = new HistoryChartSeriesRequest("/meter/Imported", "Imported", typeof(double), IsBand: false, HistoryAggregations.Delta);

        // Act
        var result = await HistoryChartQuery.QueryAsync([store], [request], At(0), At(60), bucket: null, isBars: false, CancellationToken.None);

        // Assert
        Assert.False(result.Data.IsBars);
    }

    [Fact]
    public async Task WhenAChartHasOnlyBands_ThenItHasNoBars()
    {
        // Arrange
        var store = CreateStore().Add("/pump/IsOn", At(0), 1);
        var request = new HistoryChartSeriesRequest("/pump/IsOn", "On", typeof(bool), IsBand: true, HistoryAggregations.Delta);

        // Act
        var result = await HistoryChartQuery.QueryAsync([store], [request], At(0), At(60), TimeSpan.FromHours(1), isBars: false, CancellationToken.None);

        // Assert
        Assert.False(result.Data.IsBars);
    }

    [Theory]
    [InlineData(HistoryAggregations.TimeWeightedAverage)]
    [InlineData(HistoryAggregations.SampleAverage)]
    [InlineData(HistoryAggregations.Minimum)]
    [InlineData(HistoryAggregations.Maximum)]
    [InlineData(HistoryAggregations.Sum)]
    [InlineData(HistoryAggregations.StandardDeviation)]
    [InlineData(HistoryAggregations.First)]
    [InlineData(HistoryAggregations.Last)]
    public async Task WhenALineIsInPercent_ThenItIsDrawnInPercentFromItsRecordedFractions(string aggregation)
    {
        // Arrange
        var store = CreateStore()
            .Add("/host/CpuUsage", At(10), 0.23)
            .Add("/host/CpuUsage", At(20), 0.57);
        var request = new HistoryChartSeriesRequest(
            "/host/CpuUsage", "CPU", typeof(double), IsBand: false, aggregation, Unit: StateUnit.Percent);

        // Act
        var result = await HistoryChartQuery.QueryAsync([store], [request], At(0), At(60), TimeSpan.FromMinutes(10), isBars: false, CancellationToken.None);

        // Assert
        var line = Assert.Single(result.Data.Lines);
        Assert.True(line.IsPercent);
        Assert.Equal([0.23, 0.57], Assert.Single(line.Runs).Select(point => point.Number!.Value));
    }

    [Fact]
    public async Task WhenAPercentLineCountsSamples_ThenItIsNotDrawnInPercent()
    {
        // Arrange
        var store = CreateStore()
            .Add("/host/CpuUsage", At(10), 3)
            .Add("/host/CpuUsage", At(20), 5);
        var request = new HistoryChartSeriesRequest(
            "/host/CpuUsage", "CPU", typeof(double), IsBand: false, HistoryAggregations.Count, Unit: StateUnit.Percent);

        // Act
        var result = await HistoryChartQuery.QueryAsync([store], [request], At(0), At(60), TimeSpan.FromMinutes(10), isBars: false, CancellationToken.None);

        // Assert
        var line = Assert.Single(result.Data.Lines);
        Assert.False(line.IsPercent);
        Assert.Equal([3d, 5d], Assert.Single(line.Runs).Select(point => point.Number!.Value));
    }

    [Fact]
    public async Task WhenAPercentLineIsQueriedRaw_ThenItIsDrawnInPercentWhateverTheAggregation()
    {
        // Arrange
        var store = CreateStore()
            .Add("/host/CpuUsage", At(10), 0.23)
            .Add("/host/CpuUsage", At(20), 1.2);
        var request = new HistoryChartSeriesRequest(
            "/host/CpuUsage", "CPU", typeof(double), IsBand: false, HistoryAggregations.Count, Unit: StateUnit.Percent);

        // Act
        var result = await HistoryChartQuery.QueryAsync([store], [request], At(0), At(60), bucket: null, isBars: false, CancellationToken.None);

        // Assert
        var line = Assert.Single(result.Data.Lines);
        Assert.True(line.IsPercent);
        Assert.Equal([0.23, 1.2], Assert.Single(line.Runs).Select(point => point.Number!.Value));
    }

    [Fact]
    public async Task WhenALineHasAnotherUnit_ThenItIsNotDrawnInPercent()
    {
        // Arrange
        var store = CreateStore()
            .Add("/pump/Power", At(10), 0.23)
            .Add("/pump/Power", At(20), 0.5);
        var request = new HistoryChartSeriesRequest(
            "/pump/Power", "Power", typeof(double), IsBand: false, HistoryAggregations.Last, Unit: StateUnit.Kilowatt);

        // Act
        var result = await HistoryChartQuery.QueryAsync([store], [request], At(0), At(60), bucket: null, isBars: false, CancellationToken.None);

        // Assert
        var line = Assert.Single(result.Data.Lines);
        Assert.False(line.IsPercent);
        Assert.Equal([0.23, 0.5], Assert.Single(line.Runs).Select(point => point.Number!.Value));
    }

    [Fact]
    public async Task WhenALineHasNoNumbers_ThenItHasNoRunsAndTheChartIsEmpty()
    {
        // Arrange
        var store = CreateStore();
        var request = new HistoryChartSeriesRequest("/pump/CurrentSpeed", "Pump", typeof(int), IsBand: false, HistoryAggregations.Last);

        // Act
        var result = await HistoryChartQuery.QueryAsync([store], [request], At(0), At(60), bucket: null, isBars: false, CancellationToken.None);

        // Assert
        Assert.Empty(Assert.Single(result.Data.Lines).Runs);
        Assert.True(result.Data.IsEmpty);
    }

    [Fact]
    public async Task WhenAStoreTruncates_ThenTheResultIsTruncated()
    {
        // Arrange
        var store = CreateStore().Add("/pump/CurrentSpeed", At(10), 100);
        store.IsTruncated = true;
        var request = new HistoryChartSeriesRequest("/pump/CurrentSpeed", "Pump", typeof(int), IsBand: false, HistoryAggregations.Last);

        // Act
        var result = await HistoryChartQuery.QueryAsync([store], [request], At(0), At(60), bucket: null, isBars: false, CancellationToken.None);

        // Assert
        Assert.True(result.IsTruncated);
    }

    [Fact]
    public async Task WhenALineHasANullSample_ThenItBreaksIntoTwoRuns()
    {
        // Arrange
        var store = CreateStore()
            .Add("/pump/CurrentSpeed", At(10), 100)
            .Add("/pump/CurrentSpeed", At(20), 200)
            .Add("/pump/CurrentSpeed", At(30), null)
            .Add("/pump/CurrentSpeed", At(40), 300)
            .Add("/pump/CurrentSpeed", At(50), 400);
        var request = new HistoryChartSeriesRequest("/pump/CurrentSpeed", "Pump", typeof(int), IsBand: false, HistoryAggregations.Last);

        // Act
        var result = await HistoryChartQuery.QueryAsync([store], [request], At(0), At(60), bucket: null, isBars: false, CancellationToken.None);

        // Assert
        var runs = Assert.Single(result.Data.Lines).Runs;
        Assert.Equal(2, runs.Count);
        Assert.Equal([100d, 200d], runs[0].Select(point => point.Number!.Value));
        Assert.Equal([300d, 400d], runs[1].Select(point => point.Number!.Value));
    }

    [Fact]
    public async Task WhenTwoStoresCoverTheWindow_ThenLinesAndBandsMergeBothAndTheBandLooksBackIntoTheOlderStore()
    {
        // Arrange
        var old = new TestHistoryStore(new HistoryCoverage(At(-60), At(30)), priority: 0)
            .Add("/pump/IsOn", At(-10), 1)
            .Add("/pump/CurrentSpeed", At(10), 100);
        var recent = new TestHistoryStore(new HistoryCoverage(At(30), At(120)), priority: 1)
            .Add("/pump/IsOn", At(40), 0)
            .Add("/pump/CurrentSpeed", At(40), 200);
        HistoryChartSeriesRequest[] requests =
        [
            new("/pump/CurrentSpeed", "Pump", typeof(int), IsBand: false, HistoryAggregations.Last),
            new("/pump/IsOn", "On", typeof(bool), IsBand: true, HistoryAggregations.Last)
        ];

        // Act
        var result = await HistoryChartQuery.QueryAsync([recent, old], requests, At(0), At(60), bucket: null, isBars: false, CancellationToken.None);

        // Assert
        var points = Assert.Single(result.Data.Lines).Runs.SelectMany(run => run).Select(point => point.Number!.Value).ToArray();
        Assert.Contains(100d, points);
        Assert.Contains(200d, points);
        var band = Assert.Single(result.Data.Bands);
        Assert.Equal(["Yes", "No"], band.Segments.Select(segment => segment.Label));
        Assert.Equal(At(0), band.Segments[0].Start);
        Assert.Equal(At(40), band.Segments[1].Start);
        Assert.All(band.Segments, segment => Assert.False(segment.IsUnknown));
    }

    [Fact]
    public async Task WhenAChartIsBucketed_ThenItsBandIsQueriedRawAndTheValueHeldBeforeTheWindowStartsIt()
    {
        // Arrange
        var bucket = TimeSpan.FromMinutes(10);
        var store = CreateStore()
            .Add("/pump/IsOn", At(-10), 1)
            .Add("/pump/IsOn", At(30), 0)
            .Add("/pump/CurrentSpeed", At(10), 100);
        HistoryChartSeriesRequest[] requests =
        [
            new("/pump/CurrentSpeed", "Pump", typeof(int), IsBand: false, HistoryAggregations.Last),
            new("/pump/IsOn", "On", typeof(bool), IsBand: true, HistoryAggregations.Last)
        ];

        // Act
        var result = await HistoryChartQuery.QueryAsync([store], requests, At(0), At(60), bucket, isBars: false, CancellationToken.None);

        // Assert
        var queries = store.ReceivedQueries;
        Assert.Equal(bucket, Assert.Single(queries, query => query.PropertyPath == "/pump/CurrentSpeed").Bucket);
        Assert.Null(Assert.Single(queries, query => query.PropertyPath == "/pump/IsOn").Bucket);
        Assert.Equal(bucket, result.Data.Bucket);
        var band = Assert.Single(result.Data.Bands);
        Assert.Collection(
            band.Segments,
            held => Assert.Equal((At(0), At(30), "Yes", false), (held.Start, held.End, held.Label, held.IsUnknown)),
            changed => Assert.Equal((At(30), At(60), "No", false), (changed.Start, changed.End, changed.Label, changed.IsUnknown)));
    }

    [Fact]
    public async Task WhenABandAsksForAnotherAggregationInABucketedChart_ThenItIsStillQueriedRawAsLast()
    {
        // Arrange
        var store = CreateStore().Add("/pump/IsOn", At(10), 1);
        var request = new HistoryChartSeriesRequest("/pump/IsOn", "On", typeof(bool), IsBand: true, HistoryAggregations.First);

        // Act
        await HistoryChartQuery.QueryAsync([store], [request], At(0), At(60), TimeSpan.FromMinutes(10), isBars: false, CancellationToken.None);

        // Assert
        var query = Assert.Single(store.ReceivedQueries);
        Assert.Null(query.Bucket);
        Assert.Equal(HistoryAggregations.Last, query.Aggregation);
    }

    [Fact]
    public async Task WhenTheTokenIsCanceled_ThenTheQueryIsCanceled()
    {
        // Arrange
        var store = CreateStore().Add("/pump/CurrentSpeed", At(10), 100);
        var request = new HistoryChartSeriesRequest("/pump/CurrentSpeed", "Pump", typeof(int), IsBand: false, HistoryAggregations.Last);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => HistoryChartQuery.QueryAsync([store], [request], At(0), At(60), bucket: null, isBars: false, cancellation.Token));
    }

    [Fact]
    public async Task WhenAnAggregationIsNotSupported_ThenTheQueryThrows()
    {
        // Arrange
        var store = CreateStore();
        var request = new HistoryChartSeriesRequest("/pump/CurrentSpeed", "Pump", typeof(int), IsBand: false, "Unknown");

        // Act & Assert
        await Assert.ThrowsAsync<HistoryAggregationNotSupportedException>(
            () => HistoryChartQuery.QueryAsync([store], [request], At(0), At(60), TimeSpan.FromMinutes(10), isBars: false, CancellationToken.None));
    }

    [Fact]
    public void WhenStoresCoverHistory_ThenAvailableCoverageRunsFromTheEarliestCoveredInstant()
    {
        // Arrange
        var recent = new TestHistoryStore(new HistoryCoverage(At(-30), At(60)));
        var old = new TestHistoryStore(new HistoryCoverage(At(-90), At(-60)));

        // Act
        var coverage = HistoryChartQuery.GetAvailableCoverage([recent, old], ["/pump/CurrentSpeed"], At(60));

        // Assert
        Assert.Equal(TimeSpan.FromMinutes(150), coverage);
    }

    [Fact]
    public void WhenAStoreAnswersForOtherPathsOnly_ThenItGivesTheChartNeitherCoverageNorAggregations()
    {
        // Arrange
        var recent = new TestHistoryStore(new HistoryCoverage(At(-30), At(60)));
        var other = new TestHistoryStore(new HistoryCoverage(At(-90), At(0))) { AnsweredPath = "/other/Speed" };

        // Act
        var coverage = HistoryChartQuery.GetAvailableCoverage([recent, other], ["/pump/CurrentSpeed"], At(60));
        var withOther = HistoryChartQuery.GetAvailableCoverage([recent, other], ["/pump/CurrentSpeed", "/other/Speed"], At(60));

        // Assert
        Assert.Equal((TimeSpan.FromMinutes(90), TimeSpan.FromMinutes(150)), (coverage, withOther));
        Assert.Empty(HistoryChartQuery.GetSupportedAggregations([other], "/pump/CurrentSpeed"));
        Assert.NotEmpty(HistoryChartQuery.GetSupportedAggregations([other], "/other/Speed"));
    }

    [Fact]
    public void WhenNoStoreCoversAnythingBeforeTheEnd_ThenAvailableCoverageIsNull()
    {
        // Arrange
        var later = new TestHistoryStore(new HistoryCoverage(At(70), At(80)));

        // Act
        var withLaterStore = HistoryChartQuery.GetAvailableCoverage([later], ["/pump/CurrentSpeed"], At(60));
        var withoutStore = HistoryChartQuery.GetAvailableCoverage([], ["/pump/CurrentSpeed"], At(60));

        // Assert
        Assert.Null(withLaterStore);
        Assert.Null(withoutStore);
    }

    [Theory]
    [InlineData(HistoryChartKind.Auto)]
    [InlineData(HistoryChartKind.Bar)]
    public void WhenAChartHasOnlyBands_ThenItQueriesLinesInTheBucketAndWindowOfALineChart(HistoryChartKind written)
    {
        // Arrange - Kind=Auto draws bars while no line is recorded, so only the missing line keeps the query on lines.
        HistoryChartSeriesInfo[] series =
            [new("On", null, null, HistoryChartSeriesKind.Band, StateUnit.Default, HasHistory: true, IsCumulative: false)];
        var kind = HistoryChartSeriesResolver.ResolveKind(written, "Auto", series);
        var request = new HistoryChartSeriesRequest("/pump/IsOn", "On", typeof(bool), IsBand: true, HistoryAggregations.Last);
        var range = TimeSpan.FromDays(30);
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Zurich");

        // Act
        var isBars = HistoryChartQuery.QueriesBars(kind, [request]);
        var bucket = PropertyHistoryChartModel.ResolveBucket(PropertyHistoryChartModel.Periods[0], range, zone, isBars: isBars);

        // Assert
        Assert.Equal(HistoryChartKind.Bar, kind);
        Assert.False(isBars);
        Assert.Equal(HistoryBucket.Fixed(PropertyHistoryChartModel.AutoBucket(range)), bucket);
        Assert.Equal(At(0) - range, PropertyHistoryChartModel.GetWindowStart(At(0), range, bucket));
    }

    [Fact]
    public void WhenAChartOfKindAutoHasALineThatShowsATotal_ThenItQueriesBarsInACalendarBucket()
    {
        // Arrange
        HistoryChartSeriesInfo[] series =
        [
            new("Energy", null, null, HistoryChartSeriesKind.Line, StateUnit.WattHour, HasHistory: true, IsCumulative: true, HistoryAggregations.Delta),
            new("On", null, null, HistoryChartSeriesKind.Band, StateUnit.Default, HasHistory: true, IsCumulative: false)
        ];
        var kind = HistoryChartSeriesResolver.ResolveKind(HistoryChartKind.Auto, "Auto", series);
        HistoryChartSeriesRequest[] requests =
        [
            new("/meter/Energy", "Energy", typeof(double), IsBand: false, HistoryAggregations.Delta, Unit: StateUnit.WattHour),
            new("/pump/IsOn", "On", typeof(bool), IsBand: true, HistoryAggregations.Last)
        ];
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Zurich");

        // Act
        var isBars = HistoryChartQuery.QueriesBars(kind, requests);
        var bucket = PropertyHistoryChartModel.ResolveBucket(
            PropertyHistoryChartModel.Periods[0], TimeSpan.FromDays(30), zone, isBars: isBars);

        // Assert
        Assert.True(isBars);
        Assert.Equal(HistoryBucket.Calendar(HistoryCalendarUnit.Day, zone), bucket);
    }

    [Fact]
    public async Task WhenLinesAreBucketed_ThenTheResultCarriesTheValueOfTheNewestBucketOfEach()
    {
        // Arrange
        var store = CreateStore()
            .Add("/battery/Level", At(0), 0.5)
            .Add("/battery/Level", At(60), 0.6)
            .Add("/battery/Other", At(0), 0.2);
        HistoryChartSeriesRequest[] requests =
        [
            new("/battery/Level", "Highest", typeof(double), IsBand: false, HistoryAggregations.Maximum),
            new("/battery/Other", "Other", typeof(double), IsBand: false, HistoryAggregations.Maximum)
        ];

        // Act
        var result = await HistoryChartQuery.QueryAsync(
            [store], requests, At(0), At(90), TimeSpan.FromHours(1), isBars: false, CancellationToken.None);

        // Assert - the second line has no point in the newest bucket.
        Assert.Equal([0.6, null], result.NewestBucketValues);
    }

    [Fact]
    public async Task WhenTheWindowEndsOnABucketStart_ThenTheNewestBucketIsTheOneBeforeIt()
    {
        // Arrange
        var store = CreateStore()
            .Add("/battery/Level", At(0), 1)
            .Add("/battery/Level", At(60), 2);
        var request = new HistoryChartSeriesRequest("/battery/Level", "Highest", typeof(double), IsBand: false, HistoryAggregations.Maximum);

        // Act
        var result = await HistoryChartQuery.QueryAsync(
            [store], [request], At(0), At(60), TimeSpan.FromHours(1), isBars: false, CancellationToken.None);

        // Assert
        Assert.Equal([1d], result.NewestBucketValues);
    }

    [Fact]
    public async Task WhenTheNewestIntegralIsKnownForTooLittleOfItsBucket_ThenItsValueIsNull()
    {
        // Arrange - half a day has passed, and the power was known for one hour of it.
        var (bucket, day) = ZurichDays();
        var store = new TestHistoryStore(new HistoryCoverage(day, day.AddDays(1)))
            .Add("/grid/ImportPower", new HistoryIntegralPoint(day, 500, TimeSpan.FromHours(1)));
        var request = new HistoryChartSeriesRequest(
            "/grid/ImportPower", "Import", typeof(double), IsBand: false, HistoryAggregations.Integral, Unit: StateUnit.Watt);

        // Act
        var result = await HistoryChartQuery.QueryAsync(
            [store], [request], day, day.AddHours(12), bucket, isBars: true, CancellationToken.None);

        // Assert - the bar is hidden, and so is the value.
        Assert.Equal([(double?)null], result.NewestBucketValues);
    }

    [Fact]
    public async Task WhenALineIsNegated_ThenItsNewestValueIsAsRecorded()
    {
        // Arrange
        var store = CreateStore().Add("/meter/Exported", At(0), 4_000);
        var request = new HistoryChartSeriesRequest(
            "/meter/Exported", "Exported", typeof(double), IsBand: false, HistoryAggregations.Delta, IsNegated: true);

        // Act
        var result = await HistoryChartQuery.QueryAsync(
            [store], [request], At(0), At(30), TimeSpan.FromHours(1), isBars: true, CancellationToken.None);

        // Assert
        Assert.Equal([4_000d], result.NewestBucketValues);
    }

    [Fact]
    public async Task WhenSeriesAreQueriedRawOrAreBands_ThenTheyHaveNoNewestValue()
    {
        // Arrange
        var store = CreateStore()
            .Add("/pump/CurrentSpeed", At(10), 100)
            .Add("/pump/IsOn", At(10), 1);
        HistoryChartSeriesRequest[] requests =
        [
            new("/pump/CurrentSpeed", "Speed", typeof(int), IsBand: false, HistoryAggregations.Last),
            new("/pump/IsOn", "On", typeof(bool), IsBand: true, HistoryAggregations.Last)
        ];

        // Act
        var result = await HistoryChartQuery.QueryAsync([store], requests, At(0), At(60), bucket: null, isBars: false, CancellationToken.None);

        // Assert
        Assert.Equal([null, null], result.NewestBucketValues);
    }
}
