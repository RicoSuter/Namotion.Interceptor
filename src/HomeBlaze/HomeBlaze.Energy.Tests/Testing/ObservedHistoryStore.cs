using System.Collections.Immutable;
using HomeBlaze.History.Abstractions;

namespace HomeBlaze.Energy.Tests.Testing;

/// <summary>
/// Passes everything to another store, keeps the queries and can report every result as truncated.
/// </summary>
internal sealed class ObservedHistoryStore(IHistoryStore store) : IHistoryStore
{
    public bool IsTruncating { get; set; }

    public List<HistoryQuery> Queries { get; } = [];

    public int SearchCount { get; private set; }

    public int Priority => store.Priority;

    public ImmutableArray<HistoryCoverage> CoverageRanges => store.CoverageRanges;

    public IReadOnlySet<string> SupportedAggregations => store.SupportedAggregations;

    public async Task<HistorySeries> QueryAsync(HistoryQuery query, CancellationToken cancellationToken)
    {
        Queries.Add(query);
        var series = await store.QueryAsync(query, cancellationToken);
        return series with { IsTruncated = series.IsTruncated || IsTruncating };
    }

    public ValueTask<HistoryPoint?> GetSampleAtOrBeforeAsync(string propertyPath, DateTimeOffset asOf, CancellationToken cancellationToken) =>
        store.GetSampleAtOrBeforeAsync(propertyPath, asOf, cancellationToken);

    public ValueTask<HistoryPoint?> GetLastNumericSampleBeforeAsync(string propertyPath, DateTimeOffset before, CancellationToken cancellationToken)
    {
        SearchCount++;
        return store.GetLastNumericSampleBeforeAsync(propertyPath, before, cancellationToken);
    }
}
