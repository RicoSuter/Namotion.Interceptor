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

    /// <summary>
    /// Gets a value indicating whether the store keeps its data when the process restarts, so that its answer that
    /// nothing is recorded holds for earlier runs too.
    /// </summary>
    bool IsPersistent => false;

    /// <summary>
    /// Gets the newest finite number recorded for the property path (following move chains), to continue from it, or null
    /// if none is recorded. Unlike a query, which returns what it can read, this includes what is recorded and not saved
    /// yet, ignores the current time, and fails when a newer number could be in data that cannot be read.
    /// </summary>
    /// <exception cref="IOException">Data that can hold a newer number cannot be read.</exception>
    /// <exception cref="InvalidOperationException">The store is persistent and not running.</exception>
    ValueTask<HistoryPoint?> GetLastRecordedNumberAsync(string propertyPath, CancellationToken cancellationToken) =>
        IsPersistent && CoverageRanges.IsEmpty
            ? throw new InvalidOperationException("The history store is not running.")
            : GetLastNumericSampleBeforeAsync(propertyPath, DateTimeOffset.MaxValue, cancellationToken);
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
public record HistoryQuery(
    string PropertyPath,
    DateTimeOffset From,
    DateTimeOffset To,
    HistoryBucket? Bucket = null,
    string Aggregation = HistoryAggregations.Last,
    int MaxPoints = 10_000,
    HistoryPoint? CarrySeed = null)
{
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
