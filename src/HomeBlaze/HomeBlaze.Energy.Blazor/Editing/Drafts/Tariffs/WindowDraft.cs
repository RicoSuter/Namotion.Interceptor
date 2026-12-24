using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Tariffs;

namespace HomeBlaze.Energy.Blazor.Editing.Drafts.Tariffs;

/// <summary>A time with its own price while it is edited.</summary>
public sealed class WindowDraft : DraftItem
{
    /// <summary>Every day.</summary>
    internal const TariffDays AllDays = TariffDays.Weekday | TariffDays.Saturday | TariffDays.SundayAndHoliday;

    internal WindowDraft(TimeOnly from, TimeOnly to, TariffDays days = AllDays)
    {
        From = from;
        To = to;
        Days = days;
    }

    internal TariffDays Days { get; set; }

    internal TimeOnly From { get; set; }

    /// <summary>00:00 for the end of the day. Before <see cref="From"/>, it is in the early morning of the same day.</summary>
    internal TimeOnly To { get; set; }

    internal decimal? ImportPrice { get; set; }

    internal decimal? ExportPrice { get; set; }

    internal static WindowDraft FromConfiguration(TariffWindowConfiguration window) =>
        new(window.From, window.To, window.Days) { ImportPrice = window.ImportPrice, ExportPrice = window.ExportPrice };

    internal WindowDraft Copy() => new(From, To, Days) { ImportPrice = ImportPrice, ExportPrice = ExportPrice };

    internal TariffWindowConfiguration ToConfiguration() =>
        new() { Days = Days, From = From, To = To, ImportPrice = ImportPrice, ExportPrice = ExportPrice };
}
