using HomeBlaze.History.Abstractions;

namespace HomeBlaze.History.Components.Shared;

/// <summary>
/// The buckets of a history chart.
/// </summary>
internal static class HistoryChartBuckets
{
    /// <summary>
    /// Gets the start of every bucket that a query of [<paramref name="from"/>, <paramref name="to"/>) in
    /// <paramref name="bucket"/> returns, ascending: at most <see cref="HistoryChartData.MaximumBarCount"/>, the newest ones. The first bucket
    /// can start before <paramref name="from"/>.
    /// </summary>
    public static IReadOnlyList<DateTimeOffset> GetStarts(DateTimeOffset from, DateTimeOffset to, HistoryBucket bucket)
    {
        if (from >= to)
        {
            return [];
        }

        var starts = new List<DateTimeOffset>();
        for (var start = BucketAlignment.FirstBucketStart(from, to, bucket, HistoryChartData.MaximumBarCount);
             start < to;
             start = BucketAlignment.Next(start, bucket))
        {
            starts.Add(start);
        }

        return starts;
    }

    /// <summary>
    /// Gets the typical length of a bucket: its size, or for a calendar period a day, a week, 31 days or 366 days, the
    /// longest the period can be apart from a change of the clocks.
    /// </summary>
    public static TimeSpan GetNominalLength(HistoryBucket bucket) => bucket.FixedSize ?? bucket.CalendarUnit switch
    {
        HistoryCalendarUnit.Day => TimeSpan.FromDays(1),
        HistoryCalendarUnit.Week => TimeSpan.FromDays(7),
        HistoryCalendarUnit.Month => TimeSpan.FromDays(31),
        _ => TimeSpan.FromDays(366)
    };
}
