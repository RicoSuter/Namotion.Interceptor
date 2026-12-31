using HomeBlaze.History.Abstractions;

namespace HomeBlaze.History.Components.Shared;

/// <summary>
/// What a history chart draws over one time window: lines for numbers and bands for states.
/// The chart view draws again only when it gets another instance.
/// </summary>
/// <remarks>
/// The view throws an <see cref="ArgumentException"/> for a window that ends before it starts, points that are not in time
/// order or not in the window, bars that break a rule of <see cref="IsBars"/>, and bands whose segments do not fill the window.
/// </remarks>
/// <param name="From">The start of the window.</param>
/// <param name="To">The end of the window.</param>
public sealed record HistoryChartData(DateTimeOffset From, DateTimeOffset To)
{
    /// <summary>Gets the most bars a line has. A window with more buckets shows the newest ones.</summary>
    public static int MaximumBarCount => 1000;

    /// <summary>Gets the bucket of the points, or null for raw samples.</summary>
    public HistoryBucket? Bucket { get; init; }

    /// <summary>Gets the number series in legend order.</summary>
    public IReadOnlyList<HistoryChartLine> Lines { get; init; } = [];

    /// <summary>Gets the state series in legend order.</summary>
    public IReadOnlyList<HistoryChartBand> Bands { get; init; } = [];

    /// <summary>
    /// Gets whether the lines are drawn as bars, one group per bucket, because every line has a total per bucket: the
    /// increase of a counter (<see cref="HistoryAggregations.Delta"/>) or a time integral
    /// (<see cref="HistoryAggregations.Integral"/>). Bars need a <see cref="Bucket"/>, lines of the same unit, and one point
    /// per bucket at its start, which <see cref="BucketAlignment.Start"/> gets.
    /// </summary>
    public bool IsBars { get; init; }

    /// <summary>Throws when the chart cannot draw the data as it is meant.</summary>
    /// <exception cref="ArgumentException">The data breaks a rule that the remarks of this type list.</exception>
    internal void Validate()
    {
        if (From > To)
        {
            throw new ArgumentException($"The window must not end before it starts: it is from {From:O} to {To:O}.");
        }

        if (IsBars && Bucket is null)
        {
            throw new ArgumentException($"Bars need a {nameof(Bucket)}.");
        }

        // The first bucket can start before the window.
        var earliest = Bucket is { } bucket ? BucketAlignment.Start(From, bucket) : From;
        for (var index = 0; index < Lines.Count; index++)
        {
            ValidateLine(Lines[index], earliest);
        }

        for (var index = 0; index < Bands.Count; index++)
        {
            ValidateBand(Bands[index]);
        }
    }

    private void ValidateLine(HistoryChartLine line, DateTimeOffset earliest)
    {
        if (IsBars && line.Unit != Lines[0].Unit)
        {
            throw new ArgumentException(
                $"Bars need lines of the same unit: '{line.Label}' has {line.Unit} and '{Lines[0].Label}' has {Lines[0].Unit}.");
        }

        DateTimeOffset? previous = null;
        for (var index = 0; index < line.Points.Count; index++)
        {
            var timestamp = line.Points[index].Timestamp;
            if (timestamp < previous)
            {
                throw new ArgumentException($"The points of line '{line.Label}' must be in time order: {timestamp:O} is after {previous:O}.");
            }

            // A point outside would stretch the time axis beyond the window.
            if (timestamp < earliest || timestamp > To)
            {
                throw new ArgumentException($"The points of line '{line.Label}' must be in the window from {From:O} to {To:O}: one is at {timestamp:O}.");
            }

            if (IsBars)
            {
                ValidateBar(line, timestamp, previous);
            }

            previous = timestamp;
        }
    }

    private void ValidateBar(HistoryChartLine line, DateTimeOffset timestamp, DateTimeOffset? previous)
    {
        if (timestamp == previous)
        {
            throw new ArgumentException($"Line '{line.Label}' has two bars for the bucket at {timestamp:O}.");
        }

        if (BucketAlignment.Start(timestamp, Bucket!.Value) != timestamp)
        {
            throw new ArgumentException($"A bar of line '{line.Label}' is at {timestamp:O}, which is not the start of a bucket.");
        }
    }

    private void ValidateBand(HistoryChartBand band)
    {
        var position = From;
        for (var index = 0; index < band.Segments.Count; index++)
        {
            var segment = band.Segments[index];
            if (segment.Start != position || segment.End < segment.Start)
            {
                throw new ArgumentException(
                    $"The segments of band '{band.Label}' must fill the window in time order: the one at index {index} starts at {segment.Start:O}, not at {position:O}, or ends before it starts.");
            }

            position = segment.End;
        }

        if (position != To)
        {
            throw new ArgumentException($"The segments of band '{band.Label}' must fill the window: they end at {position:O}, not at {To:O}.");
        }
    }
}
