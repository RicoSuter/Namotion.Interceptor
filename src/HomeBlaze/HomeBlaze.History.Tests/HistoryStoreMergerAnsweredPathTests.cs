using HomeBlaze.History.Abstractions;

namespace HomeBlaze.History.Tests;

public class HistoryStoreMergerAnsweredPathTests
{
    private static readonly DateTimeOffset Origin = new(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);

    public static TheoryData<string, int?> Queries
    {
        get
        {
            var queries = new TheoryData<string, int?> { { HistoryAggregations.Last, null } };
            foreach (var aggregation in HistoryAggregations.All)
            {
                queries.Add(aggregation, 60);
            }

            return queries;
        }
    }

    [Theory]
    [MemberData(nameof(Queries))]
    public async Task WhenAStoreDoesNotAnswerForAPath_ThenTheQueryIsAnsweredAsWithoutIt(string aggregation, int? bucketMinutes)
    {
        // Arrange
        var recorded = CreateRecordedStore();
        var other = CreateOtherStore();
        HistoryBucket? bucket = bucketMinutes is { } minutes ? TimeSpan.FromMinutes(minutes) : null;
        var query = new HistoryQuery("device", At(0), At(120), bucket, aggregation);
        var expected = await new[] { recorded }.QueryHistoryAsync(query, CancellationToken.None);

        // Act
        var series = await new[] { recorded, other }.QueryHistoryAsync(query, CancellationToken.None);

        // Assert
        Assert.Contains(expected.Points, point => point.Number is not null);
        Assert.Equal(expected.Points.AsEnumerable(), series.Points);
        Assert.Equal(expected.CoverageRanges.AsEnumerable(), series.CoverageRanges);
        Assert.Empty(other.ReceivedQueries);
    }

    [Fact]
    public async Task WhenAStoreDoesNotAnswerForAPath_ThenItDoesNotVouchForItsHeldValue()
    {
        // Arrange: the other store covers the gap of the first one, so it would carry the value through it.
        var recorded = CreateRecordedStore();
        recorded.CoverageRanges = [new HistoryCoverage(At(0), At(10)), new HistoryCoverage(At(70), At(120))];
        var stores = new[] { recorded, CreateOtherStore() };

        // Act
        var unknown = await stores.GetValueAtAsync("device", At(75), CancellationToken.None);
        var known = await stores.GetValueAtAsync("device", At(95), CancellationToken.None);

        // Assert
        Assert.Null(unknown);
        Assert.Equal(3d, known?.Number);
    }

    [Fact]
    public async Task WhenSeveralPathsAreQueried_ThenEachIsAnsweredByItsStores()
    {
        // Arrange
        var recorded = CreateRecordedStore();
        var other = CreateOtherStore();

        // Act
        var series = await new[] { recorded, other }.QueryHistoryAsync(
            ["other", "device"], At(0), At(60), TimeSpan.FromMinutes(60), HistoryAggregations.Last, 100, CancellationToken.None);

        // Assert
        Assert.Equal([50d, 1d], series.Select(result => result.Points.Single().Number));
        Assert.Equal(["other"], other.ReceivedQueries.Select(query => query.PropertyPath));
    }

    private static DateTimeOffset At(double minutes) => Origin.AddMinutes(minutes);

    // Covers no bucket completely, so a store that does would be preferred.
    private static FakeHistoryStore CreateRecordedStore() => new FakeHistoryStore
    {
        Priority = 50,
        CurrentCoverage = new HistoryCoverage(At(1), At(119))
    }.AddSample(At(5), 1).AddSample(At(90), 3);

    private static FakeHistoryStore CreateOtherStore() => new FakeHistoryStore
    {
        Priority = 100,
        AnsweredPaths = new HashSet<string> { "other" },
        CurrentCoverage = new HistoryCoverage(At(-60), At(120))
    }.AddSample(At(20), 50);
}
