using System.Collections.Immutable;

namespace HomeBlaze.Energy.Tariffs;

/// <summary>
/// The data of a tariff. Prices are per kWh in one currency.
/// </summary>
/// <param name="DefaultImportPrice">Applies where no window matches, also in a period without a price of its own.</param>
/// <param name="DefaultExportPrice">Applies where no window matches, and to windows without an export price, also in a period without a price of its own.</param>
/// <param name="Windows">The windows of the days that are in no period. They do not overlap on a shared day type. A default array counts as empty.</param>
/// <param name="Periods">Periods that do not overlap. A default array counts as empty.</param>
/// <param name="Holidays">Local dates that count as <see cref="TariffDays.SundayAndHoliday"/>. A default array counts as empty.</param>
internal sealed record TariffDefinition(
    decimal DefaultImportPrice,
    decimal DefaultExportPrice,
    ImmutableArray<TariffWindow> Windows,
    ImmutableArray<TariffPeriod> Periods,
    ImmutableArray<DateOnly> Holidays);
