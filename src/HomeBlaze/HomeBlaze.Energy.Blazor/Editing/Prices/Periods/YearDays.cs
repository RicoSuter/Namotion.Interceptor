using HomeBlaze.Energy.Blazor.Editing.Drafts.Tariffs;

namespace HomeBlaze.Energy.Blazor.Editing.Prices.Periods;

/// <summary>The days of a year that periods cover. They count in a leap year, so that 29 February is one of them.</summary>
internal static class YearDays
{
    private const int LeapYear = 2000;
    private const int DaysPerYear = 366;

    // Four seasons are the most common price list with periods.
    private const int SuggestedMonths = 3;

    private static readonly DateOnly LeapDay = new(LeapYear, 2, 29);

    /// <summary>Whether there is such a day.</summary>
    public static bool Exists(int month, decimal? day) =>
        month is >= 1 and <= 12 && day is >= 1m and <= 31m && day == (int)day && day <= DateTime.DaysInMonth(LeapYear, month);

    /// <summary>Whether both days of a period exist.</summary>
    public static bool IsValid(PeriodDraft period) => Exists(period.FromMonth, period.FromDay) && Exists(period.ToMonth, period.ToDay);

    /// <summary>Whether an existing day is in a valid period.</summary>
    public static bool Contains(PeriodDraft period, int month, decimal? day) => GetDays(period).Contains(GetDay(month, day));

    /// <summary>Whether a valid period is the whole year.</summary>
    public static bool IsWholeYear(PeriodDraft period) => GetDays(period).Count() == DaysPerYear;

    /// <summary>Gets the parts of the year that no valid period covers, each with its first and last day.</summary>
    public static IReadOnlyList<(DateOnly From, DateOnly To)> GetUncovered(IEnumerable<PeriodDraft> periods)
    {
        var covered = periods.Where(IsValid).SelectMany(GetDays).ToHashSet();
        var parts = new List<(int From, int To)>();
        for (var day = 0; day < DaysPerYear; day++)
        {
            if (covered.Contains(day))
            {
                continue;
            }

            if (parts is [.., var last] && last.To == day - 1)
            {
                parts[^1] = (last.From, day);
            }
            else
            {
                parts.Add((day, day));
            }
        }

        // One that reaches over the new year is one part.
        if (parts is [{ From: 0 } first, .., { To: DaysPerYear - 1 } end])
        {
            parts.RemoveAt(parts.Count - 1);
            parts[0] = (end.From, first.To);
        }

        return [.. parts.Select(part => (GetDate(part.From), GetDate(part.To)))];
    }

    /// <summary>
    /// Finds the next days that no valid period covers, up to the next period but at most three months. They do not start on 29 February, which a period
    /// until 28 February leaves out, and which alone is no part of the year that anybody has prices for.
    /// </summary>
    /// <param name="periods">The periods.</param>
    /// <param name="previous">The period after which to look, or null to start with the year.</param>
    /// <returns>The first and the last day, or null when no days are left.</returns>
    public static (DateOnly From, DateOnly To)? FindFree(IReadOnlyCollection<PeriodDraft> periods, PeriodDraft? previous)
    {
        var uncovered = GetUncovered(periods)
            .Where(part => part != (LeapDay, LeapDay))
            .Select(part => part.From == LeapDay ? (From: LeapDay.AddDays(1), part.To) : part)
            .ToArray();
        if (uncovered.Length == 0)
        {
            return null;
        }

        var start = previous is not null && IsValid(previous) ? GetDay(previous.ToMonth, previous.ToDay) + 1 : 0;
        var (first, last) = uncovered.MinBy(part => GetDistance(start, GetDay(part.From.Month, part.From.Day)));
        var from = GetDay(first.Month, first.Day);
        var month = (first.Month - 1 + SuggestedMonths) % 12 + 1;
        var end = GetDay(month, Math.Min(first.Day, DateTime.DaysInMonth(LeapYear, month)));
        var length = Math.Min(GetDistance(from, end) - 1, GetDistance(from, GetDay(last.Month, last.Day)));
        var to = GetDate((from + length) % DaysPerYear);
        return (first, LeavesOutLeapDay(to, periods) ? LeapDay : to);
    }

    /// <summary>Whether a period ends on 28 February while no period covers 29 February, which then has the prices of the rest of the year.</summary>
    public static bool LeavesOutLeapDay(PeriodDraft period, IReadOnlyCollection<PeriodDraft> periods) =>
        IsValid(period) && LeavesOutLeapDay(GetDate(GetDay(period.ToMonth, period.ToDay)), periods);

    private static bool LeavesOutLeapDay(DateOnly lastDay, IReadOnlyCollection<PeriodDraft> periods) =>
        lastDay == LeapDay.AddDays(-1) && !periods.Any(period => IsValid(period) && Contains(period, LeapDay.Month, LeapDay.Day));

    private static int GetDistance(int from, int to) => (to - from + DaysPerYear) % DaysPerYear;

    private static IEnumerable<int> GetDays(PeriodDraft period)
    {
        var from = GetDay(period.FromMonth, period.FromDay);
        var to = GetDay(period.ToMonth, period.ToDay);
        var count = (to - from + DaysPerYear) % DaysPerYear + 1;
        return Enumerable.Range(from, count).Select(day => day % DaysPerYear);
    }

    private static int GetDay(int month, decimal? day) => new DateOnly(LeapYear, month, (int)day.GetValueOrDefault()).DayOfYear - 1;

    private static DateOnly GetDate(int day) => new DateOnly(LeapYear, 1, 1).AddDays(day);
}
