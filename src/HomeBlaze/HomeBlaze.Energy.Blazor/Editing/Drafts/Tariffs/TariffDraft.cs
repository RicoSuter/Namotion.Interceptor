using HomeBlaze.Energy.Configuration;

namespace HomeBlaze.Energy.Blazor.Editing.Drafts.Tariffs;

/// <summary>The tariff while it is edited. Its own prices are those of the days that are in no period.</summary>
public sealed class TariffDraft : PricesDraft
{
    internal TariffDraft(TariffConfiguration tariff)
    {
        Currency = tariff.Currency;
        ImportPrice = tariff.ImportPrice;
        ExportPrice = tariff.ExportPrice;
        Windows.AddRange(tariff.Windows.Where(window => window is not null).Select(WindowDraft.FromConfiguration));
        Periods.AddRange(Sort(tariff.Periods.Where(period => period is not null).Select(PeriodDraft.From)));
        Holidays.AddRange(tariff.Holidays.Distinct());
    }

    /// <summary>As entered, empty for the currency of the computer.</summary>
    internal string? Currency { get; set; }

    /// <summary>Whether the dialog has chosen the currency.</summary>
    internal bool IsCurrencySuggested { get; set; }

    internal List<PeriodDraft> Periods { get; } = [];

    internal List<DateOnly> Holidays { get; } = [];

    /// <summary>
    /// Sorts the periods by their first day. Not called while a date is typed, because the field would move away under the fingers of the owner.
    /// </summary>
    internal void SortPeriods()
    {
        PeriodDraft[] periods = [.. Sort(Periods)];
        Periods.Clear();
        Periods.AddRange(periods);
    }

    internal TariffConfiguration ToConfiguration() => new()
    {
        Currency = string.IsNullOrWhiteSpace(Currency) ? null : Currency,
        ImportPrice = ImportPrice,
        ExportPrice = ExportPrice,
        Windows = [.. Windows.Select(window => window.ToConfiguration())],
        Periods = [.. Sort(Periods).Select(period => period.ToConfiguration())],
        Holidays = [.. Holidays]
    };

    private static IEnumerable<PeriodDraft> Sort(IEnumerable<PeriodDraft> periods) => periods.OrderBy(period => (period.FromMonth, period.FromDay));
}
