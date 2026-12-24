using HomeBlaze.Energy.Blazor.Editing.Drafts.Tariffs;
using HomeBlaze.Energy.Tariffs;

namespace HomeBlaze.Energy.Blazor.Editing.Prices.Times;

/// <summary>The prices of one kind of day in a part of the year.</summary>
/// <param name="Days">The kind of day.</param>
/// <param name="Spans">The parts of the day without a gap between them.</param>
internal sealed record DayPrices(TariffDays Days, IReadOnlyList<PriceSpan> Spans)
{
    private static readonly TimeSpan WholeDay = TimeSpan.FromDays(1);

    /// <summary>The kinds of days that can have their own prices.</summary>
    public static readonly TariffDays[] AllDays = [TariffDays.Weekday, TariffDays.Saturday, TariffDays.SundayAndHoliday];

    /// <summary>Gets the prices of all kinds of days.</summary>
    /// <param name="prices">The prices of the part of the year.</param>
    /// <param name="defaultImportPrice">The price where no window applies.</param>
    public static IReadOnlyList<DayPrices> Create(PricesDraft prices, decimal? defaultImportPrice) =>
        [.. AllDays.Select(days => new DayPrices(days, CreateSpans(days, prices.Windows, defaultImportPrice)))];

    /// <summary>Whether a window applies at a time of the day.</summary>
    public static bool Contains(WindowDraft window, TimeSpan time)
    {
        var (from, to) = (window.From.ToTimeSpan(), window.To.ToTimeSpan());
        if (from == to)
        {
            return from == TimeSpan.Zero;
        }

        return from < to ? time >= from && time < to : time >= from || time < to;
    }

    /// <summary>Whether two windows apply at the same time on a common day.</summary>
    public static bool Overlap(WindowDraft first, WindowDraft second) =>
        (first.Days & second.Days) != 0 && (Contains(first, second.From.ToTimeSpan()) || Contains(second, first.From.ToTimeSpan()));

    /// <summary>Creates a window for every time that has none, at the normal price.</summary>
    public static IReadOnlyList<WindowDraft> CreateWindowsForGaps(PricesDraft prices, decimal? defaultImportPrice) =>
    [
        .. Create(prices, defaultImportPrice)
            .SelectMany(day => GetGaps(day.Spans).Select(gap => (day.Days, gap.From, gap.To)))
            .GroupBy(gap => (gap.From, gap.To))
            .Select(gap => new WindowDraft(GetTime(gap.Key.From), GetTime(gap.Key.To), gap.Aggregate(default(TariffDays), (days, entry) => days | entry.Days))
            {
                ImportPrice = defaultImportPrice
            })
    ];

    private static List<PriceSpan> CreateSpans(TariffDays days, List<WindowDraft> windows, decimal? defaultImportPrice)
    {
        var ofDay = windows.Where(window => (window.Days & days) != 0).ToArray();
        TimeSpan[] borders =
        [
            .. ofDay.SelectMany(window => new[] { window.From.ToTimeSpan(), window.To.ToTimeSpan() }).Append(TimeSpan.Zero).Append(WholeDay).Distinct().Order()
        ];
        var spans = new List<PriceSpan>();
        foreach (var (from, to) in borders.Zip(borders.Skip(1)))
        {
            var applying = ofDay.Where(window => Contains(window, from)).ToArray();
            var price = applying switch
            {
                [] => defaultImportPrice,
                [var window] => window.ImportPrice,
                _ => null
            };

            // A border of a window that does not apply, such as one with an invalid time, divides nothing.
            if (spans is [.., var last] && last.Windows.SequenceEqual(applying))
            {
                spans[^1] = last with { To = to };
            }
            else
            {
                spans.Add(new PriceSpan(from, to, applying, price));
            }
        }

        return spans;
    }

    // One that reaches over midnight is one window, which covers the evening and the early morning.
    private static List<(TimeSpan From, TimeSpan To)> GetGaps(IReadOnlyList<PriceSpan> spans)
    {
        var gaps = spans.Where(span => span.Windows.Count == 0).Select(span => (span.From, span.To)).ToList();
        if (gaps is [var first, .., var last] && first.From == TimeSpan.Zero && last.To == WholeDay)
        {
            gaps.RemoveAt(gaps.Count - 1);
            gaps[0] = (last.From, first.To);
        }

        return gaps;
    }

    private static TimeOnly GetTime(TimeSpan time) => time == WholeDay ? TimeOnly.MinValue : TimeOnly.FromTimeSpan(time);
}
