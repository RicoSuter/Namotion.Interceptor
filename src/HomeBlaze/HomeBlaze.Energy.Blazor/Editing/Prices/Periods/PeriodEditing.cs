using HomeBlaze.Energy.Blazor.Editing.Drafts.Tariffs;
using HomeBlaze.Energy.Blazor.Editing.Prices.Times;

namespace HomeBlaze.Energy.Blazor.Editing.Prices.Periods;

/// <summary>Adds periods and times to a tariff, so that an owner starts from something that is right apart from its prices.</summary>
internal static class PeriodEditing
{
    /// <summary>Adds a period with the times and prices of the rest of the year for the next free dates.</summary>
    /// <returns>Null when no day is free.</returns>
    public static PeriodDraft? AddPeriod(TariffDraft tariff) => AddCopy(tariff, tariff, previous: null);

    /// <summary>Adds a period with the same times and prices as another one, for the next free dates after it.</summary>
    /// <returns>Null when no day is free.</returns>
    public static PeriodDraft? CopyPeriod(TariffDraft tariff, PeriodDraft source) => AddCopy(tariff, source, source);

    /// <summary>Adds a time with its own price: the night at first, otherwise one that the owner has to set.</summary>
    public static WindowDraft AddWindow(PricesDraft prices)
    {
        var night = new WindowDraft(new TimeOnly(22, 0), new TimeOnly(6, 0));
        var gaps = DayPrices.CreateWindowsForGaps(prices, defaultImportPrice: null);
        var window = prices.Windows.Count == 0 || gaps.Count == 0 ? night : gaps[0];
        prices.Windows.Add(window);
        return window;
    }

    private static PeriodDraft? AddCopy(TariffDraft tariff, PricesDraft source, PeriodDraft? previous)
    {
        tariff.SortPeriods();
        if (YearDays.FindFree(tariff.Periods, previous ?? tariff.Periods.LastOrDefault()) is not var (from, to))
        {
            return null;
        }

        var period = new PeriodDraft
        {
            IsOpen = true,
            FromMonth = from.Month,
            FromDay = from.Day,
            ToMonth = to.Month,
            ToDay = to.Day,
            ImportPrice = source.ImportPrice,
            ExportPrice = source.ExportPrice
        };
        period.Windows.AddRange(source.Windows.Select(window => window.Copy()));
        tariff.Periods.Add(period);
        tariff.SortPeriods();
        return period;
    }
}
