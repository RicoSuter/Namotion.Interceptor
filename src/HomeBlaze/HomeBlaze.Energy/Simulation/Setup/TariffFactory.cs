using System.Collections.Immutable;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Tariffs;

namespace HomeBlaze.Energy.Simulation.Setup;

/// <summary>
/// Creates the tariff of a simulation from its configuration.
/// </summary>
internal static class TariffFactory
{
    /// <exception cref="EnergyConfigurationException">The tariff is invalid.</exception>
    public static (TariffDefinition Definition, Tariff Tariff) Create(TariffConfiguration tariff, TimeZoneInfo timeZone)
    {
        ConfigurationCheck.ThrowIfUnknown("Tariff", tariff.UnknownSettings);

        // An editor can leave an empty text.
        if (!string.IsNullOrWhiteSpace(tariff.Currency) && !CurrencyCode.IsValid(tariff.Currency))
        {
            throw new EnergyConfigurationException(
                $"Tariff: Currency is '{tariff.Currency}'. It must be a code of three letters, such as CHF, EUR or USD.");
        }

        var definition = new TariffDefinition(
            ConfigurationCheck.GetRequired("Tariff", nameof(tariff.ImportPrice), tariff.ImportPrice),
            ConfigurationCheck.GetRequired("Tariff", nameof(tariff.ExportPrice), tariff.ExportPrice),
            CreateWindows(tariff.Windows, "Tariff window"),
            [.. tariff.Periods.Select(CreatePeriod)],
            [.. tariff.Holidays]);

        return (definition, ConfigurationCheck.Create("Tariff", () => new Tariff(definition, timeZone)));
    }

    private static TariffPeriod CreatePeriod(TariffPeriodConfiguration period, int index)
    {
        var entry = $"Tariff period {index + 1}";
        ConfigurationCheck.ThrowIfNull(entry, period);
        ConfigurationCheck.ThrowIfUnknown(entry, period.UnknownSettings);
        return new TariffPeriod(
            period.Name ?? string.Empty,
            period.FromMonth,
            period.FromDay,
            period.ToMonth,
            period.ToDay,
            CreateWindows(period.Windows ?? [], $"{entry}, window"))
        {
            DefaultImportPrice = period.ImportPrice,
            DefaultExportPrice = period.ExportPrice
        };
    }

    private static ImmutableArray<TariffWindow> CreateWindows(TariffWindowConfiguration[] windows, string entry) =>
        [.. windows.Select((window, index) => CreateWindow(window, $"{entry} {index + 1}"))];

    private static TariffWindow CreateWindow(TariffWindowConfiguration window, string entry)
    {
        ConfigurationCheck.ThrowIfNull(entry, window);
        ConfigurationCheck.ThrowIfUnknown(entry, window.UnknownSettings);
        return new TariffWindow(
            window.Days,
            window.From,
            window.To,
            ConfigurationCheck.GetRequired(entry, nameof(window.ImportPrice), window.ImportPrice),
            window.ExportPrice);
    }
}
