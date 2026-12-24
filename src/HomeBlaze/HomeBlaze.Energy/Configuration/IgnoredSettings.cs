using System.Text.Json;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Site;
using HomeBlaze.Services;

namespace HomeBlaze.Energy.Configuration;

/// <summary>
/// Finds what the configuration file of an energy manager contains without an effect.
/// </summary>
internal static class IgnoredSettings
{
    /// <summary>
    /// Finds the places of all of them, such as <c>site.gridMeters[0].isInvertd</c>.
    /// </summary>
    public static IReadOnlyList<string> Find(EnergyManager manager) =>
        [.. GetUnknownSettings(manager).SelectMany(entry => GetUnknownNames(entry.Settings).Select(name => entry.Path + name))];

    /// <summary>
    /// Removes all of them.
    /// </summary>
    public static void Remove(EnergyManager manager)
    {
        foreach (var (_, settings) in GetUnknownSettings(manager))
        {
            settings?.Clear();
        }
    }

    /// <summary>
    /// Gets the keys that name no setting.
    /// </summary>
    public static IEnumerable<string> GetUnknownNames(Dictionary<string, JsonElement>? unknownSettings) =>
        // The type is written next to the settings, and a reader that does not need it does not know it.
        unknownSettings?.Keys.Where(name => name != ConfigurableSubjectSerializer.TypeDiscriminatorPropertyName) ?? [];

    private static IEnumerable<(string Path, Dictionary<string, JsonElement>? Settings)> GetUnknownSettings(EnergyManager manager) =>
    [
        .. GetSiteSettings(manager.Site),
        .. manager.Circuits.Select(circuit => ($"{GetName(nameof(manager.Circuits))}.{circuit.Key}.", circuit.Value?.UnknownSettings)),
        .. manager.Loads.Select(load => ($"{GetName(nameof(manager.Loads))}.{load.Key}.", load.Value?.UnknownSettings)),
        .. manager.Loads.Select(load => ($"{GetName(nameof(manager.Loads))}.{load.Key}.{GetName(nameof(manager.Timing))}.", load.Value?.Timing?.UnknownSettings)),
        .. GetVehicles(manager).Select(vehicle => ($"{vehicle.Path}.", vehicle.Vehicle?.UnknownSettings)),
        ($"{GetName(nameof(manager.Timing))}.", manager.Timing.UnknownSettings),
        .. GetTariffSettings(manager.Tariff)
    ];

    private static IEnumerable<(string Path, VehicleConfiguration? Vehicle)> GetVehicles(EnergyManager manager) =>
        from load in manager.Loads
        where load.Value is ChargerLoad
        from vehicle in ((ChargerLoad)load.Value).Vehicles
        select ($"{GetName(nameof(manager.Loads))}.{load.Key}.{GetName(nameof(ChargerLoad.Vehicles))}.{vehicle.Key}", (VehicleConfiguration?)vehicle.Value);

    private static IEnumerable<(string Path, Dictionary<string, JsonElement>? Settings)> GetSiteSettings(EnergySite site)
    {
        var path = $"{GetName(nameof(EnergyManager.Site))}.";
        return
        [
            (path, site.UnknownSettings),
            .. site.GridMeters.Select((meter, index) => ($"{path}{GetName(nameof(site.GridMeters))}[{index}].", meter?.UnknownSettings)),
            .. site.ProductionMeters.Select((meter, index) => ($"{path}{GetName(nameof(site.ProductionMeters))}[{index}].", meter?.UnknownSettings)),
            .. site.Batteries.Select((battery, index) => ($"{path}{GetName(nameof(site.Batteries))}[{index}].", battery?.UnknownSettings))
        ];
    }

    private static IEnumerable<(string Path, Dictionary<string, JsonElement>? Settings)> GetTariffSettings(TariffConfiguration tariff)
    {
        var path = $"{GetName(nameof(EnergyManager.Tariff))}.";
        yield return (path, tariff.UnknownSettings);
        foreach (var entry in GetWindowSettings(path, tariff.Windows))
        {
            yield return entry;
        }

        foreach (var (index, period) in tariff.Periods.Index())
        {
            var periodPath = $"{path}{GetName(nameof(tariff.Periods))}[{index}].";
            yield return (periodPath, period?.UnknownSettings);
            foreach (var entry in GetWindowSettings(periodPath, period?.Windows ?? []))
            {
                yield return entry;
            }
        }
    }

    private static IEnumerable<(string Path, Dictionary<string, JsonElement>? Settings)> GetWindowSettings(string path, TariffWindowConfiguration[] windows) =>
        windows.Select((window, index) => ($"{path}{GetName(nameof(TariffConfiguration.Windows))}[{index}].", window?.UnknownSettings));

    private static string GetName(string propertyName) => JsonNamingPolicy.CamelCase.ConvertName(propertyName);
}
