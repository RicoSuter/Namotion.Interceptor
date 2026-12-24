using System.Collections.Immutable;

namespace HomeBlaze.Energy.Tariffs;

/// <summary>
/// The prices that apply from a day of the year to a day of the year, both included, instead of those of the tariff.
/// </summary>
/// <param name="Name">Names the period in error messages.</param>
/// <param name="FromMonth">1 to 12.</param>
/// <param name="FromDay">Day of the month, 29 February is allowed.</param>
/// <param name="ToMonth">1 to 12. A period may span the new year when it ends before it starts.</param>
/// <param name="ToDay">Day of the month, 29 February is allowed. A period ending on 28 February leaves 29 February uncovered, one ending on 29 February covers the end of February in every year.</param>
/// <param name="Windows">Windows that do not overlap on a shared day type. A default array counts as empty.</param>
internal sealed record TariffPeriod(string Name, int FromMonth, int FromDay, int ToMonth, int ToDay, ImmutableArray<TariffWindow> Windows)
{
    /// <summary>
    /// Applies where no window matches, or null for the default import price of the tariff.
    /// </summary>
    public decimal? DefaultImportPrice { get; init; }

    /// <summary>
    /// Applies where no window matches, and to windows without an export price, or null for the default export price of the tariff.
    /// </summary>
    public decimal? DefaultExportPrice { get; init; }
}
