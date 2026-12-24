using System.Collections.Immutable;
using System.Runtime.InteropServices;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.History.Abstractions;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.History.Blazor;

/// <summary>
/// A series a chart asks for.
/// </summary>
/// <param name="PropertyPath">The canonical path the history of the property is recorded under.</param>
/// <param name="Label">The label of the line or band.</param>
/// <param name="PropertyType">The type of the property, used to name its states.</param>
/// <param name="IsBand">Whether the series is drawn as a state band rather than a line.</param>
/// <param name="Aggregation">The aggregation of a line query; lines with the same aggregation share one batch. Ignored for a band, which is always queried as raw samples.</param>
/// <param name="Color">The color of a line as <see cref="HistoryChartSeriesResolver.AssignLineColors"/> returned it, which reaches the chart unchecked, or null for the next of <see cref="HistoryChartPalette.LineColors"/>.</param>
/// <param name="Unit">The unit of the property. A line in <see cref="StateUnit.Percent"/> is drawn in percent, except a count of samples.</param>
/// <param name="IsNegated">Whether a line is drawn with the opposite sign. Ignored for a band.</param>
/// <param name="IncludeValueAtStart">Whether a line also reads the value held entering the window, see <see cref="HistoryChartResult.ValuesAtStart"/>.</param>
internal sealed record HistoryChartSeriesRequest(
    string PropertyPath,
    string Label,
    Type PropertyType,
    bool IsBand,
    string Aggregation,
    string? Color = null,
    StateUnit Unit = StateUnit.Default,
    bool IsNegated = false,
    bool IncludeValueAtStart = false);

/// <summary>
/// The answer to a chart query.
/// </summary>
/// <param name="Data">What the chart draws.</param>
/// <param name="Series">The query result of each request, in request order.</param>
/// <param name="IsTruncated">Whether a series was cut to the point cap.</param>
/// <param name="ValuesAtStart">
/// The value held entering the window of each request, in request order: for a band and for a line with
/// <see cref="HistoryChartSeriesRequest.IncludeValueAtStart"/>, and null for any other request or when the value is unknown.
/// </param>
/// <param name="NewestBucketValues">
/// The number of the newest bucket of each request, the one that holds the end of the window, in request order: as
/// recorded, without the sign of <see cref="HistoryChartSeriesRequest.IsNegated"/> or the percent of the chart, and null
/// for a band, a raw query, and a bucket without a drawn value, such as an empty one or a total that is not drawn.
/// </param>
internal sealed record HistoryChartResult(
    HistoryChartData Data, IReadOnlyList<HistorySeries> Series, bool IsTruncated, IReadOnlyList<HistoryPoint?> ValuesAtStart,
    IReadOnlyList<double?> NewestBucketValues)
{
    /// <summary>Gets what a later query of the same chart needs to keep the bars of this one, or null when it cannot.</summary>
    public HistoryChartReuseState? ReuseState { get; init; }
}

/// <summary>What a calendar bar chart query recorded so that a later query of the same chart can keep its ended bars.</summary>
/// <param name="Requests">The requests of the query, in request order.</param>
/// <param name="Stores">The stores the query read.</param>
/// <param name="From">The start of the window.</param>
/// <param name="To">The end of the window.</param>
/// <param name="Bucket">The calendar bucket of the lines.</param>
/// <param name="Series">The query result of each request, in request order.</param>
/// <param name="Coverage">What the stores that answer for the requests covered together before the query ran.</param>
/// <param name="CommittedTo">The earliest end of what one of these stores covered before the query ran.</param>
internal sealed record HistoryChartReuseState(
    IReadOnlyList<HistoryChartSeriesRequest> Requests,
    IReadOnlyList<IHistoryStore> Stores,
    DateTimeOffset From,
    DateTimeOffset To,
    HistoryBucket Bucket,
    IReadOnlyList<HistorySeries> Series,
    ImmutableArray<HistoryCoverage> Coverage,
    DateTimeOffset CommittedTo);

/// <summary>
/// Queries the history of the series of a chart and builds what the chart draws. Used by the history
/// dialog and the history chart widget, so both draw the same chart.
/// </summary>
internal static class HistoryChartQuery
{
    /// <summary>Gets the history stores that <paramref name="registry"/> knows, none without a registry.</summary>
    public static IHistoryStore[] GetStores(ISubjectRegistry? registry) =>
        registry?.KnownSubjects.Keys.OfType<IHistoryStore>().ToArray() ?? [];

    /// <summary>Gets the aggregations that at least one of the stores that answer for the path supports.</summary>
    public static IReadOnlySet<string> GetSupportedAggregations(IEnumerable<IHistoryStore> stores, string propertyPath)
    {
        var aggregations = new HashSet<string>(StringComparer.Ordinal);
        foreach (var store in stores)
        {
            if (store.AnswersFor(propertyPath))
            {
                aggregations.UnionWith(store.SupportedAggregations);
            }
        }

        return aggregations;
    }

    /// <summary>Gets the text that a chart shows in place of its lines when a query failed.</summary>
    public static string GetLoadError(Exception exception) => "Could not load history: " + exception.Message;

    /// <summary>
    /// Gets whether a chart queries its lines as bars: when <paramref name="kind"/> draws bars and at least one of
    /// <paramref name="requests"/> is a line. A chart of only bands keeps the bucket and window of a line chart.
    /// </summary>
    /// <param name="kind">The kind the chart draws, see <see cref="HistoryChartSeriesResolver.ResolveKind"/>.</param>
    /// <param name="requests">The series the chart queries.</param>
    public static bool QueriesBars(HistoryChartKind kind, IReadOnlyList<HistoryChartSeriesRequest> requests)
    {
        if (!kind.IsBars())
        {
            return false;
        }

        foreach (var request in requests)
        {
            if (!request.IsBand)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Gets how much recorded history lies before <paramref name="to"/>: from the earliest instant a store
    /// that answers for one of the paths covers, or null when none covers anything before it. An auto bucket is clamped to it, so a range
    /// far wider than the recorded data still renders.
    /// </summary>
    /// <param name="stores">The history stores.</param>
    /// <param name="propertyPaths">The paths of the charted properties.</param>
    /// <param name="to">The end of the chart window.</param>
    /// <returns>The span from the earliest covered instant to <paramref name="to"/>, or null.</returns>
    public static TimeSpan? GetAvailableCoverage(
        IEnumerable<IHistoryStore> stores, IReadOnlyCollection<string> propertyPaths, DateTimeOffset to)
    {
        DateTimeOffset? earliest = null;
        foreach (var store in stores)
        {
            if (!propertyPaths.Any(store.AnswersFor))
            {
                continue;
            }

            foreach (var range in store.CoverageRanges)
            {
                if (earliest is null || range.From < earliest)
                {
                    earliest = range.From;
                }
            }
        }

        return earliest is { } start && start < to ? to - start : null;
    }

    /// <inheritdoc cref="QueryAsync(IReadOnlyList{IHistoryStore}, IReadOnlyList{HistoryChartSeriesRequest}, DateTimeOffset, DateTimeOffset, HistoryBucket?, bool, HistoryChartReuseState?, CancellationToken)"/>
    public static Task<HistoryChartResult> QueryAsync(
        IReadOnlyList<IHistoryStore> stores,
        IReadOnlyList<HistoryChartSeriesRequest> requests,
        DateTimeOffset from,
        DateTimeOffset to,
        HistoryBucket? bucket,
        bool isBars,
        CancellationToken cancellationToken) =>
        QueryAsync(stores, requests, from, to, bucket, isBars, previous: null, cancellationToken);

    /// <summary>
    /// Queries every requested series over [<paramref name="from"/>, <paramref name="to"/>) and builds lines
    /// and bands from the results. Lines are queried in <paramref name="bucket"/>, one batch per aggregation;
    /// bands are always queried as raw samples with the value held entering the window. The lines are bars when
    /// <paramref name="isBars"/> and a <paramref name="bucket"/> is given, see <see cref="HistoryChartData.IsBars"/>.
    /// A bar chart in a calendar bucket keeps the bars of <paramref name="previous"/> that ended before every store had
    /// committed what it then covered, less <see cref="SettleTime"/>, and queries its lines only from the bucket holding
    /// that instant. It queries everything when the newest bucket, the requests, the stores, the bucket or the coverage of
    /// the kept bars changed, when the window starts before that of <paramref name="previous"/> or does not end after it,
    /// and when a line was or would be cut to the point cap. A fixed bucket keeps nothing: a chart refreshes at most once
    /// per bucket, so its newest bucket always changed.
    /// </summary>
    /// <param name="stores">The history stores to merge.</param>
    /// <param name="requests">The series in legend order.</param>
    /// <param name="from">The start of the window.</param>
    /// <param name="to">The end of the window.</param>
    /// <param name="bucket">The bucket of the line queries, or null for raw samples.</param>
    /// <param name="isBars">Whether the lines are charted as bars. Every line then needs a total per bucket (<see cref="PropertyHistoryChartModel.IsBarAggregation"/>).</param>
    /// <param name="previous">The <see cref="HistoryChartResult.ReuseState"/> of the last query of the same chart, or null.</param>
    /// <param name="cancellationToken">Cancels the queries.</param>
    /// <returns>What the chart draws and the query result of each request.</returns>
    /// <exception cref="HistoryAggregationNotSupportedException">No store supports an aggregation.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="isBars"/> and a line has an aggregation that is no total per bucket.</exception>
    /// <exception cref="OperationCanceledException">The token was canceled.</exception>
    public static async Task<HistoryChartResult> QueryAsync(
        IReadOnlyList<IHistoryStore> stores,
        IReadOnlyList<HistoryChartSeriesRequest> requests,
        DateTimeOffset from,
        DateTimeOffset to,
        HistoryBucket? bucket,
        bool isBars,
        HistoryChartReuseState? previous,
        CancellationToken cancellationToken)
    {
        if (isBars)
        {
            foreach (var request in requests)
            {
                if (!request.IsBand && !PropertyHistoryChartModel.IsBarAggregation(request.Aggregation))
                {
                    throw new InvalidOperationException(
                        $"{request.Aggregation} of '{request.Label}' is no total per bucket, which bars need: use Kind=Line");
                }
            }
        }

        isBars &= bucket is not null;

        // Taken before the queries, so everything it vouches for was committed when they ran.
        var committed = isBars && bucket!.Value.CalendarUnit is not null ? GetCommittedCoverage(stores, requests) : null;
        var reuse = committed is { } current && previous is not null
            ? GetReuse(previous, current.Coverage, stores, requests, from, to, bucket!.Value)
            : null;

        var batches = new List<(List<int> Indexes, Task<IReadOnlyList<HistorySeries>> Query)>();
        foreach (var (isBand, indexes) in GroupBatches(requests))
        {
            var paths = new string[indexes.Count];
            for (var position = 0; position < paths.Length; position++)
            {
                paths[position] = requests[indexes[position]].PropertyPath;
            }

            // A bucket without a sample is null whether the value was unknown or recorded as null, so a band,
            // which tells the two apart, is always queried raw. Raw samples ignore the aggregation.
            var query = isBand
                ? stores.QueryHistoryAsync(
                    paths, from, to, null, HistoryAggregations.Last, PropertyHistoryChartModel.MaxPoints, cancellationToken)
                : stores.QueryHistoryAsync(
                    paths, reuse?.QueryFrom ?? from, to, bucket, requests[indexes[0]].Aggregation, PropertyHistoryChartModel.MaxPoints, cancellationToken);
            batches.Add((indexes, query));
        }

        // The value held entering the window: a raw query returns only the samples inside it, so a band
        // whose property last changed before 'from' would otherwise render as unknown.
        var valuesAtStart = new Task<HistoryPoint?>?[requests.Count];
        for (var index = 0; index < requests.Count; index++)
        {
            if (requests[index].IsBand || requests[index].IncludeValueAtStart)
            {
                valuesAtStart[index] = stores.GetValueAtAsync(requests[index].PropertyPath, from, cancellationToken);
            }
        }

        // Awaited together, so a failing query does not leave the others unobserved.
        var pending = new List<Task>(batches.Count + requests.Count);
        foreach (var batch in batches)
        {
            pending.Add(batch.Query);
        }

        foreach (var valueAtStart in valuesAtStart)
        {
            if (valueAtStart is not null)
            {
                pending.Add(valueAtStart);
            }
        }

        await Task.WhenAll(pending).ConfigureAwait(false);

        // A store may ignore the token and answer anyway; a superseded load must not build a chart.
        cancellationToken.ThrowIfCancellationRequested();

        var series = new HistorySeries[requests.Count];
        foreach (var (indexes, query) in batches)
        {
            var results = query.Result;
            for (var position = 0; position < indexes.Count; position++)
            {
                var index = indexes[position];
                series[index] = reuse is { } kept && !requests[index].IsBand
                    ? Concat(previous!.Series[index], kept.KeepFrom, kept.QueryFrom, results[position])
                    : results[position];
            }
        }

        // The window ends at its newest bucket, so a window that ends on a bucket start has the bucket before as its newest.
        DateTimeOffset? newestStart = bucket is { } newestBucket ? BucketAlignment.Start(to.AddTicks(-1), newestBucket) : null;
        var newestValues = new double?[requests.Count];
        var palette = new HistoryStatePalette();
        var lines = new List<HistoryChartLine>();
        var bands = new List<HistoryChartBand>();
        var isTruncated = false;
        var heldAtStart = new HistoryPoint?[requests.Count];
        for (var index = 0; index < requests.Count; index++)
        {
            heldAtStart[index] = valuesAtStart[index]?.Result;
            var request = requests[index];
            var result = series[index];
            isTruncated |= result.IsTruncated;

            if (request.IsBand)
            {
                var segments = PropertyHistoryChartModel.BuildStateSegments(
                    result.Points,
                    heldAtStart[index],
                    from,
                    to,
                    result.CoverageRanges,
                    point => PropertyHistoryChartModel.FormatDiscreteValue(point, request.PropertyType));
                // The background colors the states first, so the legend finds them in the palette.
                var background = HistoryChartPalette.BuildBandBackground(segments, from, to, palette);
                bands.Add(new HistoryChartBand(
                    request.Label, segments, background, HistoryChartPalette.BuildBandLegend(segments, palette)));
            }
            else
            {
                // A raw query returns the samples whatever its aggregation.
                var unit = bucket is null ? request.Unit : PropertyHistoryChartModel.GetPointUnit(request.Unit, request.Aggregation);
                var isPercent = unit == StateUnit.Percent;
                var (points, partialShares) = PropertyHistoryChartModel.HidePartialTotals(
                    result.Points, request.Aggregation, bucket, to, result.CoverageRanges);
                newestValues[index] = GetNewestValue(points, newestStart);
                var runs = isBars ? GetBars(points) : PropertyHistoryChartModel.SplitIntoGapRuns(points, bucket, to);
                lines.Add(new HistoryChartLine(
                    request.Label, request.Color ?? HistoryChartPalette.GetLineColor(lines.Count), runs, isPercent, unit,
                    request.IsNegated, partialShares));
            }
        }

        var data = new HistoryChartData(from, to, bucket, lines, bands, isBars);
        return new HistoryChartResult(data, series, isTruncated, heldAtStart, newestValues)
        {
            ReuseState = committed is { } state
                ? new HistoryChartReuseState(requests, stores, from, to, bucket!.Value, series, state.Coverage, state.CommittedTo)
                : null
        };
    }

    private static double? GetNewestValue(IReadOnlyList<HistoryPoint> points, DateTimeOffset? newestStart)
    {
        if (newestStart is not { } start)
        {
            return null;
        }

        for (var index = points.Count - 1; index >= 0; index--)
        {
            var timestamp = points[index].Timestamp;
            if (timestamp == start)
            {
                return points[index].Number;
            }

            if (timestamp < start)
            {
                break;
            }
        }

        return null;
    }

    /// <summary>
    /// How long before what the stores had committed a kept bar must have ended: a change reaches the stores only after
    /// the queue in front of them, with the timestamp of the change, which a source may also set earlier.
    /// </summary>
    internal static readonly TimeSpan SettleTime = TimeSpan.FromMinutes(5);

    /// <summary>
    /// The part of a previous result a query keeps: the line buckets from <paramref name="KeepFrom"/> to
    /// <paramref name="QueryFrom"/>, which it then queries from.
    /// </summary>
    private readonly record struct Reuse(DateTimeOffset KeepFrom, DateTimeOffset QueryFrom);

    private static (ImmutableArray<HistoryCoverage> Coverage, DateTimeOffset CommittedTo)? GetCommittedCoverage(
        IReadOnlyList<IHistoryStore> stores, IReadOnlyList<HistoryChartSeriesRequest> requests)
    {
        // The earliest end counts: the union would hide a store that serves an older bucket and has not flushed yet
        // behind one that covers up to now.
        var ranges = new List<HistoryCoverage>();
        DateTimeOffset? committedTo = null;
        foreach (var store in stores)
        {
            var storeRanges = store.CoverageRanges;
            if (storeRanges.IsEmpty || !requests.Any(request => store.AnswersFor(request.PropertyPath)))
            {
                continue;
            }

            ranges.AddRange(storeRanges);
            if (committedTo is null || storeRanges[^1].To < committedTo)
            {
                committedTo = storeRanges[^1].To;
            }
        }

        return committedTo is { } end ? (HistoryCoverage.Normalize(ranges), end) : null;
    }

    // A bucket that ended before every store had committed what it covered when the previous query ran holds its final
    // increase: its readings, and the reading before it that seeds it, were all recorded. Whatever still reaches a kept
    // bar later, such as a reading that arrives later than SettleTime or a move, shows with the next newest bucket.
    private static Reuse? GetReuse(
        HistoryChartReuseState previous,
        ImmutableArray<HistoryCoverage> coverage,
        IReadOnlyList<IHistoryStore> stores,
        IReadOnlyList<HistoryChartSeriesRequest> requests,
        DateTimeOffset from,
        DateTimeOffset to,
        HistoryBucket bucket)
    {
        var previousTo = previous.To;
        if (previous.Bucket != bucket ||
            from < previous.From ||
            to <= previousTo ||
            BucketAlignment.Start(to.AddTicks(-1), bucket) != BucketAlignment.Start(previousTo.AddTicks(-1), bucket) ||
            !HasSameQueries(previous.Requests, requests) ||
            !HasSameStores(previous.Stores, stores) ||
            HasTruncatedLine(previous))
        {
            return null;
        }

        // A window cut to the point cap starts later than a full query of it would.
        var keepFrom = BucketAlignment.Start(from, bucket);
        if (BucketAlignment.FirstBucketStart(from, to, bucket, PropertyHistoryChartModel.MaxPoints) != keepFrom)
        {
            return null;
        }

        var committed = previous.CommittedTo < previousTo ? previous.CommittedTo : previousTo;
        var queryFrom = BucketAlignment.Start(committed - SettleTime, bucket);
        if (queryFrom <= keepFrom)
        {
            return null;
        }

        // Retention or a store that lost history changes the kept buckets.
        var kept = new HistoryCoverage(keepFrom, queryFrom);
        return HistoryCoverage.Clip(previous.Coverage, kept).AsSpan().SequenceEqual(HistoryCoverage.Clip(coverage, kept).AsSpan())
            ? new Reuse(keepFrom, queryFrom)
            : null;
    }

    private static bool HasSameQueries(
        IReadOnlyList<HistoryChartSeriesRequest> previous, IReadOnlyList<HistoryChartSeriesRequest> requests)
    {
        if (previous.Count != requests.Count)
        {
            return false;
        }

        for (var index = 0; index < requests.Count; index++)
        {
            var request = requests[index];
            var previousRequest = previous[index];
            if (request.PropertyPath != previousRequest.PropertyPath ||
                request.IsBand != previousRequest.IsBand ||
                request.Aggregation != previousRequest.Aggregation)
            {
                return false;
            }
        }

        return true;
    }

    private static bool HasSameStores(IReadOnlyList<IHistoryStore> previous, IReadOnlyList<IHistoryStore> stores)
    {
        if (previous.Count != stores.Count)
        {
            return false;
        }

        foreach (var store in stores)
        {
            if (!Contains(previous, store))
            {
                return false;
            }
        }

        return true;
    }

    private static bool Contains(IReadOnlyList<IHistoryStore> stores, IHistoryStore store)
    {
        foreach (var candidate in stores)
        {
            if (ReferenceEquals(candidate, store))
            {
                return true;
            }
        }

        return false;
    }

    // A truncated band does not count: bands are queried over the whole window anyway.
    private static bool HasTruncatedLine(HistoryChartReuseState previous)
    {
        var requests = previous.Requests;
        for (var index = 0; index < requests.Count; index++)
        {
            if (!requests[index].IsBand && previous.Series[index].IsTruncated)
            {
                return true;
            }
        }

        return false;
    }

    // The kept buckets of the previous series followed by the queried ones. The points are ascending, so the kept ones
    // are one slice.
    private static HistorySeries Concat(
        HistorySeries previous, DateTimeOffset keepFrom, DateTimeOffset queryFrom, HistorySeries queried)
    {
        var previousPoints = previous.Points.AsSpan();
        var first = 0;
        while (first < previousPoints.Length && previousPoints[first].Timestamp < keepFrom)
        {
            first++;
        }

        var end = first;
        while (end < previousPoints.Length && previousPoints[end].Timestamp < queryFrom)
        {
            end++;
        }

        var points = new HistoryPoint[end - first + queried.Points.Length];
        previousPoints[first..end].CopyTo(points);
        queried.Points.AsSpan().CopyTo(points.AsSpan(end - first));
        var coverage = HistoryCoverage.Normalize(
            HistoryCoverage.Clip(previous.CoverageRanges, new HistoryCoverage(keepFrom, queryFrom)).Concat(queried.CoverageRanges));
        return queried with { Points = ImmutableCollectionsMarshal.AsImmutableArray(points), CoverageRanges = coverage };
    }

    // The buckets with a value as one run, without the widening of a single point, which would draw another bar.
    private static IReadOnlyList<IReadOnlyList<HistoryPoint>> GetBars(IReadOnlyList<HistoryPoint> points)
    {
        var bars = new List<HistoryPoint>(points.Count);
        foreach (var point in points)
        {
            if (point.Number is not null)
            {
                bars.Add(point);
            }
        }

        return bars.Count > 0 ? [bars] : [];
    }

    /// <summary>
    /// Groups the request indexes into query batches in order of first use: the bands in one raw batch, the
    /// lines by aggregation.
    /// </summary>
    private static List<(bool IsBand, List<int> Indexes)> GroupBatches(IReadOnlyList<HistoryChartSeriesRequest> requests)
    {
        var groups = new List<(bool IsBand, List<int> Indexes)>();
        List<int>? bands = null;
        var groupByAggregation = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        for (var index = 0; index < requests.Count; index++)
        {
            var request = requests[index];
            List<int>? group;
            if (request.IsBand)
            {
                if (bands is null)
                {
                    bands = [];
                    groups.Add((true, bands));
                }

                group = bands;
            }
            else if (!groupByAggregation.TryGetValue(request.Aggregation, out group))
            {
                group = [];
                groupByAggregation[request.Aggregation] = group;
                groups.Add((false, group));
            }

            group.Add(index);
        }

        return groups;
    }

    /// <summary>Gets whether a point of the series holds a number.</summary>
    public static bool HasNumber(HistorySeries series)
    {
        foreach (var point in series.Points)
        {
            if (point.Number is not null)
            {
                return true;
            }
        }

        return false;
    }
}
