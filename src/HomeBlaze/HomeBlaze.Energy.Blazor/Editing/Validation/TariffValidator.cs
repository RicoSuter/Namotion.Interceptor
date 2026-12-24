using HomeBlaze.Energy.Blazor.Editing.Drafts;
using HomeBlaze.Energy.Blazor.Editing.Drafts.Tariffs;
using HomeBlaze.Energy.Blazor.Editing.Prices;
using HomeBlaze.Energy.Blazor.Editing.Prices.Times;
using HomeBlaze.Energy.Blazor.Editing.Prices.Periods;
using HomeBlaze.Energy.Configuration;

namespace HomeBlaze.Energy.Blazor.Editing.Validation;

/// <summary>Checks the prices of a draft.</summary>
internal static class TariffValidator
{
    private const string PriceNeeded = "Still needed. Enter the price of one kWh.";

    public static IReadOnlyList<DraftProblem> Validate(TariffDraft tariff)
    {
        var problems = new ProblemList(EditSection.Prices);
        problems.Require(
            string.IsNullOrWhiteSpace(tariff.Currency) || CurrencyCode.IsValid(tariff.Currency), tariff, nameof(tariff.Currency), "Currency",
            "Enter its three letters, such as EUR, CHF or USD.");
        ValidateRequiredPrice(problems, tariff, nameof(tariff.ImportPrice), "What you pay", tariff.ImportPrice);
        ValidateRequiredPrice(problems, tariff, nameof(tariff.ExportPrice), "What you get", tariff.ExportPrice);
        foreach (var period in tariff.Periods)
        {
            ValidatePeriod(problems, tariff, period);
        }

        ValidateWindows(problems, tariff.Windows, PriceText.GetRestName(tariff));
        return problems.Problems;
    }

    private static void ValidateRequiredPrice(ProblemList problems, DraftItem item, string setting, string label, decimal? price)
    {
        if (price is null)
        {
            problems.AddMissing(item, setting, label, PriceNeeded);
        }
        else
        {
            problems.RequireCalculable(price, item, setting, label);
        }
    }

    private static void ValidatePeriod(ProblemList problems, TariffDraft tariff, PeriodDraft period)
    {
        var name = PriceText.GetName(period);
        var others = tariff.Periods.Where(other => other != period && YearDays.IsValid(other)).ToArray();
        ValidateDay(problems, period, nameof(period.FromDay), $"Period '{name}': first day", (period.FromMonth, period.FromDay), others);
        ValidateDay(problems, period, nameof(period.ToDay), $"Period '{name}': last day", (period.ToMonth, period.ToDay), others);
        problems.RequireCalculable(period.ImportPrice, period, nameof(period.ImportPrice), $"Period '{name}': what you pay");
        problems.RequireCalculable(period.ExportPrice, period, nameof(period.ExportPrice), $"Period '{name}': what you get");
        ValidateWindows(problems, period.Windows, name);
    }

    // Two periods with a common day always have one of their first or last days in the other one, so the mistake is at the field where it was made.
    private static void ValidateDay(ProblemList problems, PeriodDraft period, string setting, string label, (int Month, decimal? Day) date, PeriodDraft[] others)
    {
        if (!YearDays.Exists(date.Month, date.Day))
        {
            problems.Add(period, setting, label, "There is no such day.");
        }
        else if (Array.Find(others, other => YearDays.Contains(other, date.Month, date.Day)) is { } overlapping)
        {
            problems.Add(period, setting, label, $"This day is already in {Describe(overlapping)}. Change one of the two.");
        }
    }

    private static string Describe(PeriodDraft period) =>
        string.IsNullOrWhiteSpace(period.Name) ? $"'{PriceText.GetTime(period)}'" : $"'{period.Name}' ({PriceText.GetTime(period)})";

    private static void ValidateWindows(ProblemList problems, List<WindowDraft> windows, string name)
    {
        foreach (var (index, window) in windows.Index())
        {
            ValidateWindow(problems, window, $"{name}, {PriceText.GetTime(window)}", windows.Take(index));
        }
    }

    private static void ValidateWindow(ProblemList problems, WindowDraft window, string label, IEnumerable<WindowDraft> others)
    {
        problems.Require((window.Days & WindowDraft.AllDays) != 0 && (window.Days & ~WindowDraft.AllDays) == 0, window, nameof(window.Days), $"{label}: days", "Choose at least one.");
        ValidateRequiredPrice(problems, window, nameof(window.ImportPrice), $"{label}: what you pay", window.ImportPrice);
        problems.RequireCalculable(window.ExportPrice, window, nameof(window.ExportPrice), $"{label}: what you get");
        if (window.From == window.To && window.From != TimeOnly.MinValue)
        {
            problems.Add(window, nameof(window.From), $"{label}: time", "It starts and ends at the same time. Enter 00:00 to 00:00 for the whole day.");
        }
        else if (others.FirstOrDefault(other => DayPrices.Overlap(window, other)) is { } overlapping)
        {
            problems.Add(window, nameof(window.From), $"{label}: time", $"Overlaps with {PriceText.GetTime(overlapping)} on the same days. Change one of them.");
        }
    }
}
