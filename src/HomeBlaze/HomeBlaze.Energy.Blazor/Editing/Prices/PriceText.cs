using System.Globalization;
using HomeBlaze.Energy.Blazor.Editing.Drafts.Tariffs;
using HomeBlaze.Energy.Blazor.Editing.Prices.Periods;
using HomeBlaze.Energy.Blazor.Editing.Prices.Times;
using HomeBlaze.Energy.Blazor.Texts;
using HomeBlaze.Energy.Tariffs;

namespace HomeBlaze.Energy.Blazor.Editing.Prices;

/// <summary>Names days, times and periods.</summary>
internal static class PriceText
{
    /// <summary>The unit of a price, such as "CHF per kWh".</summary>
    /// <param name="currency">A currency of <see cref="CurrencyText"/>, or null for a unit without it.</param>
    public static string GetUnit(string? currency) => $"{CurrencyText.GetSign(currency)} per kWh".TrimStart();

    /// <summary>The name of one kind of day.</summary>
    public static string GetDayName(TariffDays day) => day switch
    {
        TariffDays.Weekday => "Mon to Fri",
        TariffDays.Saturday => "Sat",
        _ => "Sun, holidays"
    };

    /// <summary>Which days have other prices than Monday to Friday, as a text that follows "Mon to Fri", or null when all days have the same ones.</summary>
    /// <param name="days">The prices of all kinds of days.</param>
    public static string? GetOtherDays(IReadOnlyList<DayPrices> days)
    {
        var weekday = GetPrices(TariffDays.Weekday);
        return (GetPrices(TariffDays.Saturday).SequenceEqual(weekday), GetPrices(TariffDays.SundayAndHoliday).SequenceEqual(weekday)) switch
        {
            (true, true) => null,
            (false, true) => "other prices on Saturdays",
            (true, false) => "other prices on Sundays and holidays",
            _ => "other prices on weekends"
        };

        // Where the price changes and to which one. Two times next to each other can have the same one.
        IEnumerable<(TimeSpan From, decimal? Price)> GetPrices(TariffDays kind)
        {
            var spans = days.Single(day => day.Days == kind).Spans;
            return spans.Where((span, index) => index == 0 || span.ImportPrice != spans[index - 1].ImportPrice).Select(span => (span.From, span.ImportPrice));
        }
    }

    /// <summary>The name of a period, or its time without one.</summary>
    public static string GetName(PeriodDraft period) => string.IsNullOrWhiteSpace(period.Name) ? GetTime(period) : period.Name;

    /// <summary>The name of a period of a tariff, or of the rest of the year for the tariff itself.</summary>
    public static string GetName(PricesDraft prices, TariffDraft tariff) => prices is PeriodDraft period ? GetName(period) : GetRestName(tariff);

    /// <summary>The name of the days that are in no period.</summary>
    public static string GetRestName(TariffDraft tariff) => tariff.Periods.Count == 0 ? "Whole year" : "Rest of the year";

    /// <summary>The time of a period, such as "1 Apr to 30 Sep".</summary>
    public static string GetTime(PeriodDraft period) => YearDays.IsValid(period) && YearDays.IsWholeYear(period)
        ? "Whole year"
        : $"{FormatDay(period.FromMonth, period.FromDay)} to {FormatDay(period.ToMonth, period.ToDay)}";

    /// <summary>A part of the year, such as "1 Apr to 30 Sep".</summary>
    public static string GetTime((DateOnly From, DateOnly To) part) => part.From == part.To
        ? FormatDay(part.From.Month, part.From.Day)
        : $"{FormatDay(part.From.Month, part.From.Day)} to {FormatDay(part.To.Month, part.To.Day)}";

    /// <summary>The time of a window, such as "22:00 to 06:00".</summary>
    public static string GetTime(WindowDraft window) => $"{FormatTime(window.From)} to {FormatTime(window.To)}";

    /// <summary>Several parts of the year, such as "1 Jan to 31 Mar, 1 Jul to 31 Jul and 1 Oct to 31 Dec".</summary>
    public static string GetTimes(IReadOnlyList<(DateOnly From, DateOnly To)> parts) => parts.Count < 2
        ? string.Concat(parts.Select(GetTime))
        : $"{string.Join(", ", parts.SkipLast(1).Select(GetTime))} and {GetTime(parts[^1])}";

    /// <summary>A time of the day.</summary>
    public static string FormatTime(TimeOnly time) => time.ToString("HH:mm", CultureInfo.InvariantCulture);

    /// <summary>A time of the day, which is 24:00 for its end.</summary>
    public static string FormatTime(TimeSpan time) => string.Create(CultureInfo.InvariantCulture, $"{(int)time.TotalHours:00}:{time.Minutes:00}");

    /// <summary>A price per kWh, with at least two decimals.</summary>
    public static string FormatPrice(decimal price) => price.ToString("0.00##", CultureInfo.CurrentCulture);

    /// <summary>The short name of a month, also of one that does not exist.</summary>
    public static string GetMonthName(int month) =>
        month is >= 1 and <= 12 ? CultureInfo.InvariantCulture.DateTimeFormat.GetAbbreviatedMonthName(month) : $"{month}";

    private static string FormatDay(int month, decimal? day) => $"{day?.ToString("0.##", CultureInfo.CurrentCulture) ?? "?"} {GetMonthName(month)}";
}
