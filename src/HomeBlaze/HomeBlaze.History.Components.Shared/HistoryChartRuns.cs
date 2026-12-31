using HomeBlaze.History.Abstractions;

namespace HomeBlaze.History.Components.Shared;

/// <summary>
/// The gap-free runs of a line, each of which the chart draws as one line.
/// </summary>
internal static class HistoryChartRuns
{
    /// <summary>
    /// Splits a point sequence into contiguous runs of numeric points, breaking at every gap,
    /// such as an empty bucket. Each run renders as one chart line so gaps appear as visual breaks.
    /// A single-point run is widened into a flat two-point run so a line chart draws it, ending at the
    /// earliest of the end of its <paramref name="bucket"/>, the next point in
    /// <paramref name="points"/>, and <paramref name="windowEnd"/>. A null bucket (raw samples) holds the
    /// point until the next point or the window end.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<HistoryPoint>> Split(
        IReadOnlyList<HistoryPoint> points, HistoryBucket? bucket, DateTimeOffset windowEnd)
    {
        var runs = new List<IReadOnlyList<HistoryPoint>>();
        List<HistoryPoint>? current = null;
        foreach (var point in points)
        {
            if (!HistoryChartLine.TryGetNumber(point, out _))
            {
                AddRun(runs, current, bucket, point.Timestamp < windowEnd ? point.Timestamp : windowEnd);
                current = null;
                continue;
            }

            current ??= new List<HistoryPoint>();
            current.Add(point);
        }

        AddRun(runs, current, bucket, windowEnd);
        return runs;
    }

    private static void AddRun(
        List<IReadOnlyList<HistoryPoint>> runs, List<HistoryPoint>? run, HistoryBucket? bucket, DateTimeOffset limit)
    {
        if (run is not { Count: > 0 })
        {
            return;
        }

        if (run.Count == 1)
        {
            var point = run[0];
            var end = limit;
            if (bucket is { } size)
            {
                var widthEnd = BucketAlignment.Next(point.Timestamp, size);
                if (widthEnd < end)
                {
                    end = widthEnd;
                }
            }

            run.Add(point with { Timestamp = end });
        }

        runs.Add(run);
    }
}
