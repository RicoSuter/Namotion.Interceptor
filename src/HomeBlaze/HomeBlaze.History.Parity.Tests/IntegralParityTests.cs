using HomeBlaze.History.Abstractions;
using HomeBlaze.History.InMemory;
using HomeBlaze.History.Sqlite;
using Xunit;

namespace HomeBlaze.History.Parity.Tests;

/// <summary>
/// Integral in one-hour buckets, so a value in W integrates to Wh: 1000 W held for half an hour is 500 Wh.
/// </summary>
public class IntegralParityTests
{
    private static readonly DateTimeOffset Base = ParityClock.Base;
    private static readonly TimeSpan Hour = TimeSpan.FromHours(1);

    private static HistoryQuery Integral(double fromHour, double toHour, HistoryPoint? carrySeed = null) =>
        new("/a/Power", Base.AddHours(fromHour), Base.AddHours(toHour))
        {
            Bucket = Hour,
            Aggregation = HistoryAggregations.Integral,
            MaxPoints = 1000,
            CarrySeed = carrySeed
        };

    private static TimeSpan[] KnownDurations(HistorySeries series) =>
        series.Points.Select(point => Assert.IsType<HistoryIntegralPoint>(point).KnownDuration).ToArray();

    [Theory]
    [MemberData(nameof(ParityStores.Stores), MemberType = typeof(ParityStores))]
    public async Task WhenAValueChangesInsideTheBucket_ThenEachValueCountsForHowLongItHeld(ParityStoreFactory factory)
    {
        // Arrange - 1000 W holds [0, 0.5 h), 2000 W holds [0.5 h, 1 h): 500 Wh + 1000 Wh.
        using var store = factory.Create();
        store.Record("/a/Power", Base, 1000d, typeof(double));
        store.Record("/a/Power", Base.AddMinutes(30), 2000d, typeof(double));
        await store.FlushAsync();

        // Act
        var series = store.Query(Integral(0, 1));

        // Assert
        ParityAssert.NumbersEqual([1500d], series);
        Assert.Equal([Hour], KnownDurations(series));
    }

    [Theory]
    [MemberData(nameof(ParityStores.Stores), MemberType = typeof(ParityStores))]
    public async Task WhenTheValueIsHeldIntoLaterBuckets_ThenEachBucketIntegratesTheHeldValue(ParityStoreFactory factory)
    {
        // Arrange - the seed 600 W holds into the first bucket, -400 W (export) holds from 1.5 h on.
        using var store = factory.Create();
        store.Record("/a/Power", Base.AddMinutes(90), -400d, typeof(double));
        await store.FlushAsync();
        var seed = new HistoryPoint(Base.AddMinutes(-5), 600d, null);

        // Act
        var series = store.Query(Integral(0, 3, seed));

        // Assert - 600 Wh; 300 Wh - 200 Wh; -400 Wh.
        ParityAssert.NumbersEqual([600d, 100d, -400d], series);
        Assert.Equal([Hour, Hour, Hour], KnownDurations(series));
    }

    [Theory]
    [MemberData(nameof(ParityStores.Stores), MemberType = typeof(ParityStores))]
    public async Task WhenTheValueIsRecordedAsNull_ThenThatTimeAddsNothingAndIsNotKnown(ParityStoreFactory factory)
    {
        // Arrange - 1000 W for 20 minutes, unknown for 30 minutes, then 3000 W for 10 minutes.
        using var store = factory.Create();
        store.Record("/a/Power", Base, 1000d, typeof(double?));
        store.Record("/a/Power", Base.AddMinutes(20), null, typeof(double?));
        store.Record("/a/Power", Base.AddMinutes(50), 3000d, typeof(double?));
        await store.FlushAsync();

        // Act
        var series = store.Query(Integral(0, 1));

        // Assert - 1000 W * 1/3 h + 3000 W * 1/6 h.
        ParityAssert.NumbersEqual([1000d / 3 + 500d], series);
        Assert.Equal([TimeSpan.FromMinutes(30)], KnownDurations(series));
    }

    [Theory]
    [MemberData(nameof(ParityStores.Stores), MemberType = typeof(ParityStores))]
    public async Task WhenCoverageStartsInsideTheBucket_ThenOnlyTheCoveredKnownTimeCounts(ParityStoreFactory factory)
    {
        // Arrange - recording starts at 15 minutes; the value is unknown until its first sample at 30 minutes.
        using var store = factory.CreateCoveredFrom(Base.AddMinutes(15));
        store.Record("/a/Power", Base.AddMinutes(30), 1200d, typeof(double));
        await store.FlushAsync();

        // Act
        var series = store.Query(Integral(0, 1));

        // Assert - a lower bound over the half hour the value was known.
        ParityAssert.NumbersEqual([600d], series);
        Assert.Equal([TimeSpan.FromMinutes(30)], KnownDurations(series));
    }

    [Theory]
    [MemberData(nameof(ParityStores.Stores), MemberType = typeof(ParityStores))]
    public async Task WhenTheValueIsNeverKnownInACoveredBucket_ThenTheBucketHasNoValue(ParityStoreFactory factory)
    {
        // Arrange - nothing recorded and nothing held.
        using var store = factory.Create();
        await store.FlushAsync();

        // Act
        var series = store.Query(Integral(0, 1));

        // Assert
        ParityAssert.NumbersEqual([null], series);
        Assert.Equal([TimeSpan.Zero], KnownDurations(series));
    }

    [Theory]
    [MemberData(nameof(ParityStores.Stores), MemberType = typeof(ParityStores))]
    public async Task WhenTheQueryEndsInsideTheBucket_ThenTheBucketIntegratesUpToTheEnd(ParityStoreFactory factory)
    {
        // Arrange - 2000 W from the start, queried up to 15 minutes.
        using var store = factory.Create();
        store.Record("/a/Power", Base, 2000d, typeof(double));
        await store.FlushAsync();

        // Act
        var series = store.Query(Integral(0, 0.25));

        // Assert
        ParityAssert.NumbersEqual([500d], series);
        Assert.Equal([TimeSpan.FromMinutes(15)], KnownDurations(series));
    }

    [Theory]
    [MemberData(nameof(ParityStores.Stores), MemberType = typeof(ParityStores))]
    public async Task WhenSamplesHaveIrregularSubSecondTimestamps_ThenAFullyKnownBucketIsKnownForItsWholeLength(ParityStoreFactory factory)
    {
        // Arrange - the seed holds from the bucket start, then a sample every few seconds at an uneven tick, as a live meter
        // records them. Summing the durations as seconds lost a tick to rounding in about half of such buckets.
        using var store = factory.Create();
        var random = new Random(1);
        var ticks = 0L;
        while ((ticks += random.NextInt64(TimeSpan.TicksPerSecond, 10 * TimeSpan.TicksPerSecond)) < TimeSpan.TicksPerHour)
        {
            store.Record("/a/Power", Base.AddTicks(ticks), 100d + random.Next(1000), typeof(double));
        }

        await store.FlushAsync();
        var seed = new HistoryPoint(Base.AddMinutes(-1), 50d, null);

        // Act
        var series = store.Query(Integral(0, 1, seed));

        // Assert
        Assert.Equal([Hour], KnownDurations(series));
    }

    [Theory]
    [MemberData(nameof(ParityStores.Stores), MemberType = typeof(ParityStores))]
    public async Task WhenTheValueIsNaN_ThenThatTimeAddsNothingAndIsNotKnown(ParityStoreFactory factory)
    {
        // Arrange - 1000 W for half an hour, then NaN.
        using var store = factory.Create();
        store.Record("/a/Power", Base, 1000d, typeof(double));
        store.Record("/a/Power", Base.AddMinutes(30), double.NaN, typeof(double));
        await store.FlushAsync();

        // Act
        var series = store.Query(Integral(0, 1));

        // Assert
        ParityAssert.NumbersEqual([500d], series);
        Assert.Equal([TimeSpan.FromMinutes(30)], KnownDurations(series));
    }

    [Theory]
    [MemberData(nameof(ParityStores.Stores), MemberType = typeof(ParityStores))]
    public async Task WhenTheSeedIsNaN_ThenTheBucketHasNoKnownValue(ParityStoreFactory factory)
    {
        // Arrange
        using var store = factory.Create();
        await store.FlushAsync();
        var seed = new HistoryPoint(Base.AddMinutes(-5), double.NaN, null);

        // Act
        var series = store.Query(Integral(0, 1, seed));

        // Assert
        ParityAssert.NumbersEqual([null], series);
        Assert.Equal([TimeSpan.Zero], KnownDurations(series));
    }

    [Theory]
    [MemberData(nameof(ParityStores.Stores), MemberType = typeof(ParityStores))]
    public async Task WhenADayBucketHasTheClocksChange_ThenItIntegratesItsRealLength(ParityStoreFactory factory)
    {
        // Arrange - 1000 W held through the Zurich day the clocks spring forward, which is 23 hours long.
        var zurich = TimeZoneInfo.FindSystemTimeZoneById("Europe/Zurich");
        var day = BucketAlignment.LocalTimeToInstant(new DateTime(2026, 3, 29), zurich);
        using var store = factory.Create();
        store.Record("/a/Power", day.AddHours(-1), 1000d, typeof(double));
        await store.FlushAsync();

        // Act
        var series = store.Query(new HistoryQuery("/a/Power", day, day.AddHours(23))
        {
            Bucket = HistoryBucket.Calendar(HistoryCalendarUnit.Day, zurich),
            Aggregation = HistoryAggregations.Integral,
            MaxPoints = 1000
        });

        // Assert
        ParityAssert.NumbersEqual([23_000d], series);
        Assert.Equal([TimeSpan.FromHours(23)], KnownDurations(series));
    }

    [Theory]
    [MemberData(nameof(ParityStores.Stores), MemberType = typeof(ParityStores))]
    public async Task WhenIntegralOnATextProperty_ThenThrows(ParityStoreFactory factory)
    {
        // Arrange - a string property lives in value_json, which has no number to integrate.
        using var store = factory.Create();
        store.Record("/a/Note", Base.AddSeconds(1), "hello", typeof(string));
        await store.FlushAsync();

        // Act & Assert
        Assert.Throws<HistoryAggregationNotSupportedException>(() =>
            store.Query(new HistoryQuery("/a/Note", Base, Base.AddHours(1))
            {
                Bucket = Hour,
                Aggregation = HistoryAggregations.Integral,
                MaxPoints = 1000
            }));
    }

    [Fact]
    public async Task WhenBucketsAreServedByTwoStores_ThenTheHeldValueCarriesIntoTheLiveStore()
    {
        // Arrange - SQLite records from the start and last flushed 3 s before now; the in-memory store started at 2 h
        // and recorded nothing, so the value held entering its bucket comes from SQLite.
        var now = Base;
        var directory = Path.Combine(Path.GetTempPath(), "hb-integral-" + Guid.NewGuid().ToString("N"));
        var persistent = new SqliteHistoryStore(50, directory, PartitionInterval.Weekly, TimeSpan.FromDays(30), 8192, () => now);
        try
        {
            persistent.Record("/a/Power", Base.AddMinutes(30), 1000d, typeof(double));
            persistent.Record("/a/Power", Base.AddMinutes(90), 3000d, typeof(double));
            now = Base.AddHours(2);
            var live = new InMemoryHistoryStore(100, 1000, TimeSpan.FromHours(1), 8192, () => now);
            now = Base.AddMinutes(150).AddSeconds(-3);
            await persistent.FlushAsync(CancellationToken.None);
            now = Base.AddMinutes(150);

            // Act
            var series = await new IHistoryStore[] { live, persistent }.QueryHistoryAsync(
                new HistoryQuery("/a/Power", Base, now) { Bucket = Hour, Aggregation = HistoryAggregations.Integral, MaxPoints = 1000 },
                CancellationToken.None);

            // Assert - 1000 W for the second half hour; 1000 W then 3000 W; 3000 W held into the live half hour.
            ParityAssert.NumbersEqual([500d, 2000d, 1500d], series);
            Assert.Equal([TimeSpan.FromMinutes(30), Hour, TimeSpan.FromMinutes(30)], KnownDurations(series));
        }
        finally
        {
            persistent.Dispose();
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch (DirectoryNotFoundException)
            {
                // Nothing was written.
            }
        }
    }
}
