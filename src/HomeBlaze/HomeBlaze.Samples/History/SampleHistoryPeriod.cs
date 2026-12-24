using HomeBlaze.History.Abstractions;

namespace HomeBlaze.Samples.History;

/// <summary>
/// The time that a sample history fills: the last days before the recording of the real history began.
/// </summary>
/// <remarks>
/// The samples must neither overlap with recorded time, where the house has real values, nor close a gap between recorded times, through which an old
/// value of the house would seem to hold.
/// </remarks>
/// <param name="From">The start, at local midnight.</param>
/// <param name="Until">The end.</param>
internal readonly record struct SampleHistoryPeriod(DateTimeOffset From, DateTimeOffset Until)
{
    /// <summary>The number of whole days.</summary>
    public const int Days = 14;

    /// <summary>The number of days that are of interest. What was recorded only before them does not count.</summary>
    public const int RecentDays = 30;

    /// <summary>
    /// Finds the time, or null when the real history covers the recent days from their start on.
    /// </summary>
    /// <param name="recorded">The time that the real history has recorded.</param>
    /// <param name="now">The current time.</param>
    /// <param name="timeZone">The time zone of the days.</param>
    public static SampleHistoryPeriod? Find(IEnumerable<HistoryCoverage> recorded, DateTimeOffset now, TimeZoneInfo timeZone)
    {
        var recent = now.AddDays(-RecentDays);
        var until = now;
        var earlier = DateTimeOffset.MinValue;
        foreach (var range in recorded)
        {
            if (range.To <= recent)
            {
                earlier = range.To > earlier ? range.To : earlier;
            }
            else if (range.From < until)
            {
                until = range.From;
            }
        }

        if (until <= recent)
        {
            return null;
        }

        var from = GetMidnight(until, -Days, timeZone);
        if (from <= earlier)
        {
            from = GetMidnight(earlier, 1, timeZone);
        }

        return from < until ? new SampleHistoryPeriod(from, until) : null;
    }

    /// <summary>
    /// Gets the start of a local day.
    /// </summary>
    /// <param name="time">A time.</param>
    /// <param name="days">The number of days after the local day of the time.</param>
    /// <param name="timeZone">The time zone of the day.</param>
    public static DateTimeOffset GetMidnight(DateTimeOffset time, int days, TimeZoneInfo timeZone) =>
        BucketAlignment.LocalTimeToInstant(TimeZoneInfo.ConvertTime(time, timeZone).Date.AddDays(days), timeZone);
}
