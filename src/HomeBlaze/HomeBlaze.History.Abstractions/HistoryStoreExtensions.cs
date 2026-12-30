using HomeBlaze.History.Abstractions.Querying;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.History.Abstractions;

/// <summary>
/// Finds the history stores and reads across all of them.
/// </summary>
public static class HistoryStoreExtensions
{
    /// <summary>
    /// Gets the history stores that are known at the time of the call. Call it again to find stores added later.
    /// </summary>
    public static IEnumerable<IHistoryStore> GetHistoryStores(this ISubjectRegistry registry) =>
        registry.KnownSubjects.Keys.OfType<IHistoryStore>();

    /// <summary>
    /// Queries the store set for a single property path, merging the results across stores.
    /// Higher-priority stores win overlapping ranges and identical timestamps. The coverage of a
    /// bucketed result starts at its first bucket start rather than at <see cref="HistoryQuery.From"/>.
    /// </summary>
    public static Task<HistorySeries> QueryHistoryAsync(
        this IEnumerable<IHistoryStore> stores, HistoryQuery query, CancellationToken cancellationToken) =>
        HistoryStoreMerger.QueryAsync(stores, query, cancellationToken);

    /// <summary>
    /// Fans the query out across multiple property paths that share the same time range, bucket,
    /// aggregation, and point cap. Returns one <see cref="HistorySeries"/> per path, in input order.
    /// The per-path queries may run concurrently. This is a thin fan-out, not an engine change.
    /// </summary>
    public static async Task<IReadOnlyList<HistorySeries>> QueryHistoryAsync(
        this IEnumerable<IHistoryStore> stores,
        IReadOnlyList<string> propertyPaths,
        DateTimeOffset from,
        DateTimeOffset to,
        HistoryBucket? bucket,
        string aggregation,
        int maxPoints,
        CancellationToken cancellationToken)
    {
        var ordered = stores.ToArray();
        var tasks = new Task<HistorySeries>[propertyPaths.Count];
        for (var index = 0; index < propertyPaths.Count; index++)
        {
            var query = new HistoryQuery(propertyPaths[index], from, to)
            {
                Bucket = bucket,
                Aggregation = aggregation,
                MaxPoints = maxPoints
            };
            tasks[index] = ordered.QueryHistoryAsync(query, cancellationToken);
        }

        return await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    /// <summary>
    /// Gets the value held at <paramref name="asOf"/> from the store set: the newest sample at or before
    /// it, taking the first hit in priority order. A store whose coverage holds the instant without a
    /// sample vouches that the value did not change since the start of that coverage range, so the value
    /// held just before that start is looked up the same way, also in the other stores. A raw query only
    /// returns the samples inside its window, so a caller that renders a held value (the state timeline)
    /// needs this to know what the value was entering the window. Returns null when the value is unknown:
    /// no store has a sample at or before the instant inside the coverage that reaches it without a gap.
    /// </summary>
    public static Task<HistoryPoint?> GetValueAtAsync(
        this IEnumerable<IHistoryStore> stores, string propertyPath, DateTimeOffset asOf, CancellationToken cancellationToken) =>
        HistoryStoreMerger.GetValueAtAsync(stores, propertyPath, asOf, cancellationToken);
}
