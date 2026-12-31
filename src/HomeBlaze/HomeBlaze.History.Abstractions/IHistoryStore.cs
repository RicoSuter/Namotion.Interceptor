using System.Collections.Immutable;
using System.Text.Json;

namespace HomeBlaze.History.Abstractions;

/// <summary>
/// Plain query interface for a time-series history store. Deliberately not an
/// <c>IInterceptorSubject</c>, so the recording and query engine stays free of graph
/// coupling and a future generic engine can implement it directly. Stores are consumed as
/// an <see cref="IEnumerable{T}"/> of <see cref="IHistoryStore"/>; HomeBlaze supplies that
/// set from the registry's known subjects (its store subjects implement this interface).
/// </summary>
public interface IHistoryStore
{
    /// <summary>
    /// Gets the store priority. Higher values are preferred for overlapping ranges.
    /// </summary>
    int Priority { get; }

    /// <summary>
    /// Gets the ordered, non-overlapping, store-wide half-open time ranges [From, To) for which
    /// this store guarantees complete recording across every eligible property. The immutable
    /// snapshot can change between reads as the store records, restarts, loses continuity, or
    /// evicts data.
    /// </summary>
    ImmutableArray<HistoryCoverage> CoverageRanges { get; }

    /// <summary>
    /// Gets the aggregation identifiers (see <see cref="HistoryAggregations"/>) this store supports.
    /// </summary>
    IReadOnlySet<string> SupportedAggregations { get; }

    /// <summary>
    /// Whether the <see cref="CoverageRanges"/> of the store can still grow, also while it is still opening and has none. False for one whose
    /// history is finished, such as an import, and for one that was started disabled, has failed or has stopped. Whoever waits until all stores
    /// have recorded a time must not wait for it.
    /// </summary>
    /// <remarks>A store that wraps another one must pass on its value.</remarks>
    bool IsRecording => true;

    /// <summary>
    /// Queries the store for raw samples (when <see cref="HistoryQuery.Bucket"/> is null)
    /// or bucketed aggregates. Returns at most <see cref="HistoryQuery.MaxPoints"/> points,
    /// ascending by timestamp.
    /// </summary>
    Task<HistorySeries> QueryAsync(HistoryQuery query, CancellationToken cancellationToken);

    /// <summary>
    /// Gets the most recent sample at or before <paramref name="asOf"/> for the property path
    /// (following move chains), or null if none. The result is coverage-scoped: null when
    /// <paramref name="asOf"/> is not covered, and never a sample older than the start of the
    /// coverage range containing <paramref name="asOf"/>. Coverage ranges are half-open, so an
    /// <paramref name="asOf"/> exactly at a range's end is not covered. Used by TimeWeightedAverage and Integral
    /// integration and Last LOCF gap-fill.
    /// </summary>
    ValueTask<HistoryPoint?> GetSampleAtOrBeforeAsync(
        string propertyPath, DateTimeOffset asOf, CancellationToken cancellationToken);

    /// <summary>
    /// Gets the most recent sample with a finite numeric value strictly before <paramref name="before"/> for the property
    /// path (following move chains), regardless of coverage, or null if none. The result's <see cref="HistoryPoint.Json"/>
    /// is null.
    /// </summary>
    ValueTask<HistoryPoint?> GetLastNumericSampleBeforeAsync(
        string propertyPath, DateTimeOffset before, CancellationToken cancellationToken);
}

/// <summary>
/// The store-wide, half-open time window [From, To) for which a store guarantees complete history.
/// </summary>
public readonly record struct HistoryCoverage(DateTimeOffset From, DateTimeOffset To)
{
    /// <summary>
    /// Gets a value indicating whether this coverage fully contains <paramref name="other"/>.
    /// </summary>
    public bool Contains(HistoryCoverage other) => other.From >= From && other.To <= To;

    /// <summary>
    /// Returns the intersection with <paramref name="other"/>, or null when they do not overlap.
    /// </summary>
    public HistoryCoverage? Intersect(HistoryCoverage other)
    {
        var from = From > other.From ? From : other.From;
        var to = To < other.To ? To : other.To;
        return from < to ? new HistoryCoverage(from, to) : null;
    }

    /// <summary>
    /// Returns the ordered, non-overlapping form of <paramref name="ranges"/>: empty ranges are
    /// dropped and touching or overlapping ranges are merged. This is the shape every
    /// <see cref="IHistoryStore.CoverageRanges"/> snapshot must have.
    /// </summary>
    public static ImmutableArray<HistoryCoverage> Normalize(IEnumerable<HistoryCoverage> ranges)
    {
        var builder = ImmutableArray.CreateBuilder<HistoryCoverage>();
        foreach (var range in ranges.Where(range => range.From < range.To).OrderBy(range => range.From))
        {
            if (builder.Count > 0 && range.From <= builder[^1].To)
            {
                var previous = builder[^1];
                builder[^1] = previous with { To = range.To > previous.To ? range.To : previous.To };
            }
            else
            {
                builder.Add(range);
            }
        }

        return builder.ToImmutable();
    }

    /// <summary>
    /// Clips <paramref name="ranges"/> to <paramref name="window"/> and normalizes the result.
    /// </summary>
    public static ImmutableArray<HistoryCoverage> Clip(
        IEnumerable<HistoryCoverage> ranges, HistoryCoverage window) =>
        Normalize(ranges
            .Select(range => range.Intersect(window))
            .Where(range => range is not null)
            .Select(range => range!.Value));

    /// <summary>
    /// Returns how much of <paramref name="window"/> the normalized <paramref name="ranges"/> cover.
    /// </summary>
    public static TimeSpan CoveredDuration(ImmutableArray<HistoryCoverage> ranges, HistoryCoverage window)
    {
        var covered = TimeSpan.Zero;
        foreach (var range in ranges)
        {
            if (range.From >= window.To)
            {
                break;
            }

            if (range.Intersect(window) is { } overlap)
            {
                covered += overlap.To - overlap.From;
            }
        }

        return covered;
    }

    /// <summary>
    /// Returns the start of the range in the normalized <paramref name="ranges"/> that contains
    /// <paramref name="instant"/>, or null when no range contains it.
    /// </summary>
    public static DateTimeOffset? CoverageStartAt(ImmutableArray<HistoryCoverage> ranges, DateTimeOffset instant)
    {
        foreach (var range in ranges)
        {
            if (range.From > instant)
            {
                break;
            }

            if (instant < range.To)
            {
                return range.From;
            }
        }

        return null;
    }
}

/// <summary>
/// A single history query. A null <see cref="Bucket"/> requests raw samples.
/// </summary>
/// <param name="PropertyPath">The path of the property, see <see cref="HistoryPaths"/>.</param>
/// <param name="From">The start of the range, inclusive. A bucketed query starts at the start of the bucket that contains it.</param>
/// <param name="To">The end of the range, exclusive.</param>
public record HistoryQuery(string PropertyPath, DateTimeOffset From, DateTimeOffset To)
{
    // Options are init properties: a further constructor parameter would break every compiled plugin.

    /// <summary>
    /// Gets the bucket to aggregate over, or null for raw samples.
    /// </summary>
    public HistoryBucket? Bucket { get; init; }

    /// <summary>
    /// Gets the aggregation of a bucketed query, see <see cref="HistoryAggregations"/>.
    /// </summary>
    public string Aggregation { get; init; } = HistoryAggregations.Last;

    /// <summary>
    /// Gets the most points the result may have. The newest are kept.
    /// </summary>
    public int MaxPoints { get; init; } = 10_000;

    /// <summary>
    /// Gets the value a bucketed query starts from, or null when the store looks it up. The query across several stores
    /// sets it for each store, so a caller leaves it null.
    /// </summary>
    public HistoryPoint? CarrySeed { get; init; }

    /// <summary>
    /// Validates the query invariants required by every history store and the cross-store merger.
    /// </summary>
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(PropertyPath))
        {
            throw new ArgumentException("A property path is required.", nameof(PropertyPath));
        }

        if (From >= To)
        {
            throw new ArgumentException("The query start must be earlier than its end.", nameof(From));
        }

        if (Bucket is { FixedSize: { } size } && size <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(Bucket), "The bucket size must be positive.");
        }

        if (Bucket is { FixedSize: null, CalendarUnit: var unit } && (unit is null || !Enum.IsDefined(unit.Value)))
        {
            throw new ArgumentOutOfRangeException(nameof(Bucket), "The bucket needs a positive size or a calendar unit.");
        }

        if (string.IsNullOrWhiteSpace(Aggregation))
        {
            throw new ArgumentException("An aggregation is required.", nameof(Aggregation));
        }

        if (MaxPoints <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxPoints), "The point limit must be positive.");
        }
    }
}

/// <summary>
/// A single point in a history series. <see cref="Number"/> carries numeric values,
/// and <see cref="Json"/> carries string and enum values. Both null encodes an explicit
/// null sample or a bucket with no known value.
/// </summary>
public record HistoryPoint(DateTimeOffset Timestamp, double? Number, JsonElement? Json);

/// <summary>
/// The result of a history query: the points for a property path, ascending by timestamp,
/// whether the result was truncated to fit the point cap, and the effective store coverage
/// within the requested range. A bucketed result of the merger reports the coverage from the
/// start of its first bucket instead, so it spans what the oldest bucket aggregated (history.md).
/// </summary>
public record HistorySeries(
    string PropertyPath,
    ImmutableArray<HistoryPoint> Points,
    bool IsTruncated,
    ImmutableArray<HistoryCoverage> CoverageRanges);
