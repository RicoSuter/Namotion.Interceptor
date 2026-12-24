using HomeBlaze.Energy.Configuration;

namespace HomeBlaze.Energy.Blazor.Editing.Drafts.Tariffs;

/// <summary>A part of the year with its own prices while it is edited, the whole year at first. Without a price it has the one of the tariff.</summary>
public sealed class PeriodDraft : PricesDraft
{
    internal PeriodDraft()
        : this(new TariffPeriodConfiguration())
    {
    }

    private PeriodDraft(TariffPeriodConfiguration period)
    {
        Name = period.Name;
        FromMonth = period.FromMonth;
        FromDay = period.FromDay;
        ToMonth = period.ToMonth;
        ToDay = period.ToDay;
        ImportPrice = period.ImportPrice;
        ExportPrice = period.ExportPrice;
        Windows.AddRange((period.Windows ?? []).Where(window => window is not null).Select(WindowDraft.FromConfiguration));
    }

    internal string? Name { get; set; }

    internal int FromMonth { get; set; }

    /// <summary>As entered, also when it is no day of the month.</summary>
    internal decimal? FromDay { get; set; }

    internal int ToMonth { get; set; }

    /// <inheritdoc cref="FromDay" />
    internal decimal? ToDay { get; set; }

    internal static PeriodDraft From(TariffPeriodConfiguration period) => new(period);

    internal TariffPeriodConfiguration ToConfiguration() => new()
    {
        Name = Name,
        FromMonth = FromMonth,
        FromDay = ToWholeDay(FromDay),
        ToMonth = ToMonth,
        ToDay = ToWholeDay(ToDay),
        ImportPrice = ImportPrice,
        ExportPrice = ExportPrice,
        Windows = [.. Windows.Select(window => window.ToConfiguration())]
    };

    // 0 is no day, so the energy manager rejects it. The dialog does so before.
    private static int ToWholeDay(decimal? day) => day is >= 1m and <= 31m && day == decimal.Truncate(day.Value) ? (int)day : 0;
}
