using HomeBlaze.Energy.Blazor.Texts;
using HomeBlaze.Energy.Blazor.Timelines.Stretches;

namespace HomeBlaze.Energy.Blazor.Timelines.Blocks;

/// <summary>
/// The vertical time axis of a day. It shows whole hours with the same height, so a day on which the clock changes is shorter or longer.
/// </summary>
/// <param name="From">The start of the shown time.</param>
/// <param name="To">The end of the shown time.</param>
internal sealed record TimelineAxis(DateTimeOffset From, DateTimeOffset To)
{
    /// <summary>The height of an hour in pixels.</summary>
    public const double HourHeight = 48;

    private const int MinimumHours = 6;

    private static readonly TimeSpan Margin = TimeSpan.FromMinutes(30);

    /// <summary>The height in pixels.</summary>
    public double Height => GetTop(To);

    /// <summary>The whole hours from the start to the end.</summary>
    public IEnumerable<DateTimeOffset> Hours => Enumerable.Range(0, (int)(To - From).TotalHours + 1).Select(hour => From.AddHours(hour));

    /// <summary>Gets the distance of a time from the top in pixels.</summary>
    public double GetTop(DateTimeOffset time) => (time - From).TotalHours * HourHeight;

    /// <summary>
    /// Creates the axis for what changed on a day, with some time before and after it. A car that only stands there changes nothing,
    /// unless it still waits.
    /// </summary>
    /// <param name="timeline">The day.</param>
    /// <param name="date">The date of the day.</param>
    /// <param name="timeZone">The zone of the installation, in which the day begins and ends.</param>
    public static TimelineAxis Create(DayTimeline timeline, DateOnly date, TimeZoneInfo timeZone)
    {
        var (dayStart, dayEnd) = (LocalDay.GetStart(date, timeZone), LocalDay.GetStart(date.AddDays(1), timeZone));
        var dayHours = (int)(dayEnd - dayStart).TotalHours;
        var changes = GetChanges(timeline).DefaultIfEmpty(GetMiddle(timeline)).ToArray();

        var first = Math.Max(0, (int)Math.Floor((changes.Min() - Margin - dayStart).TotalHours));
        var last = Math.Min(dayHours, (int)Math.Ceiling((changes.Max() + Margin - dayStart).TotalHours));
        var missing = Math.Max(0, MinimumHours - (last - first));
        first = Math.Max(0, first - missing / 2);
        last = Math.Min(dayHours, Math.Max(last, first + MinimumHours));
        first = Math.Max(0, Math.Min(first, last - MinimumHours));
        return new TimelineAxis(dayStart.AddHours(first), dayStart.AddHours(last));
    }

    // Of the longest time in which a car stood there, because the rest of the day can be missing.
    private static DateTimeOffset GetMiddle(DayTimeline timeline)
    {
        var longest = timeline.Left.Stretches.Concat(timeline.Right.Stretches).MaxBy(stretch => stretch.To - stretch.From);
        var (from, to) = longest is null ? (timeline.From, timeline.To) : (longest.From, longest.To);
        return from + (to - from) / 2;
    }

    private static IEnumerable<DateTimeOffset> GetChanges(DayTimeline timeline)
    {
        foreach (var session in timeline.Sessions)
        {
            if (timeline.IsArrival(session))
            {
                yield return session.PluggedInAt;
            }

            if (session.UnpluggedAt is { } unpluggedAt && unpluggedAt <= timeline.To)
            {
                yield return unpluggedAt;
            }
        }

        foreach (var stretch in timeline.Left.Stretches.Concat(timeline.Right.Stretches))
        {
            if (stretch.Kind == StretchKind.Charging)
            {
                yield return stretch.From;
                yield return stretch.To;
            }
            else if (stretch is { Kind: StretchKind.Waiting, IsOngoing: true })
            {
                yield return stretch.To;
            }
        }
    }
}
