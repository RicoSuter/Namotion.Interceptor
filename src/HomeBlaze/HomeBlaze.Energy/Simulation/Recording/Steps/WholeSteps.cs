using HomeBlaze.History.Abstractions;

namespace HomeBlaze.Energy.Simulation.Recording.Steps;

/// <summary>
/// Reduces recorded time to whole steps. A step in which two stores have recorded a part each is answered by one of them only, so it would count
/// as recorded by the stores together but never by the answer.
/// </summary>
internal static class WholeSteps
{
    /// <summary>
    /// Gets the whole steps within each range. A range without any is empty or ends before it starts.
    /// </summary>
    /// <param name="ranges">The recorded time, each range of a single store or of a single answer.</param>
    /// <param name="step">The length of a step.</param>
    public static IEnumerable<HistoryCoverage> Within(IEnumerable<HistoryCoverage> ranges, TimeSpan step) =>
        ranges.Select(range => new HistoryCoverage(GetNextStart(range.From, step), BucketAlignment.BucketStart(range.To, step)));

    private static DateTimeOffset GetNextStart(DateTimeOffset time, TimeSpan step)
    {
        var start = BucketAlignment.BucketStart(time, step);
        return start == time ? start : start + step;
    }
}
