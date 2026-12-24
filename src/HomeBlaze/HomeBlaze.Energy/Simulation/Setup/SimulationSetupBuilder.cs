using System.Collections.Immutable;
using System.Globalization;
using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Simulation.House;
using HomeBlaze.Energy.Simulation.Recording.Sources;
using HomeBlaze.Energy.Site;
using HomeBlaze.Energy.Surplus;

namespace HomeBlaze.Energy.Simulation.Setup;

/// <summary>
/// Creates the setup of a simulation from the configuration of an energy manager.
/// </summary>
/// <param name="manager">The manager with the configuration.</param>
/// <param name="paths">Resolves the paths of the configuration.</param>
/// <param name="timeZone">The time zone of the installation.</param>
internal sealed class SimulationSetupBuilder(EnergyManager manager, RecordedPaths paths, TimeZoneInfo timeZone)
{
    /// <summary>
    /// Creates the setup and checks the whole configuration.
    /// </summary>
    /// <param name="now">The current time, which decides about the start when none is configured.</param>
    /// <exception cref="EnergyConfigurationException">The configuration is invalid.</exception>
    public SimulationSetup Build(DateTimeOffset now)
    {
        try
        {
            return BuildChecked(now);
        }
        catch (OverflowException)
        {
            // Of numbers that are only too large together, so no entry can be named.
            throw new EnergyConfigurationException(ConfigurationCheck.TooLarge);
        }
    }

    private SimulationSetup BuildChecked(DateTimeOffset now)
    {
        ConfigurationCheck.ThrowIfUndefined(manager.NotifyAbout);
        var site = manager.Site;
        ConfigurationCheck.ThrowIfUnknown("Site", site.UnknownSettings);
        ConfigurationCheck.ThrowIfUnknown("Timing", manager.Timing.UnknownSettings);
        if (site.GridMeters.Length == 0)
        {
            throw new EnergyConfigurationException("Site: GridMeters is empty. At least one grid meter is required.");
        }

        if (site.Voltage is < EnergySite.MinimumVoltage or > EnergySite.MaximumVoltage)
        {
            throw new EnergyConfigurationException(string.Create(
                CultureInfo.InvariantCulture,
                $"Site: Voltage is {site.Voltage}. It must be from {EnergySite.MinimumVoltage} to {EnergySite.MaximumVoltage}."));
        }

        // Without one there is nothing to move to the surplus, and a saving of 0 would look like a result.
        if (manager.Loads.Count == 0)
        {
            throw new EnergyConfigurationException("Loads is empty. At least one load is required.");
        }

        var grid = CreatePowers("Grid meter", site.GridMeters);
        var production = CreatePowers("Production meter", site.ProductionMeters);
        var (batteries, battery) = BatteryFactory.Create(site.Batteries, paths);
        var loads = SimulatedLoadFactory.Create(manager, paths);
        var circuits = manager.Circuits.Select(circuit => CreateCircuit(circuit.Key, circuit.Value)).ToImmutableArray();
        var (definition, tariff) = TariffFactory.Create(manager.Tariff, timeZone);
        var options = ConfigurationCheck.Create(
            "Site", () => new SimulationOptions(CreateSiteOptions(site, battery), battery, loads, circuits, tariff, timeZone));

        // It checks how loads and circuits are connected.
        _ = ConfigurationCheck.Create("Circuits", () => new SimulationEngine(options));

        var sources = new RecordedSources(
            grid, production, site.ProductionIncludesBattery, batteries, [.. loads.Select(load => load.Charger)])
        {
            Vehicles = [.. loads.SelectMany(load => load.Vehicles?.Vehicles ?? []).Select(vehicle => vehicle.Vehicle)],
            IsControllingPath = paths.FindOwn(manager, nameof(manager.IsControlling)),
            OtherManagers = OtherManagers.Find(manager, loads.Select(load => load.Charger.Id), paths)
        };
        return new SimulationSetup(SimulationSetup.GetStart(manager.SimulationStart, now, timeZone), sources, options, definition);
    }

    private ImmutableArray<RecordedPower> CreatePowers(string kind, PowerMeterReference[] meters) =>
    [
        .. meters.Select((meter, index) =>
        {
            var entry = $"{kind} {index + 1}";
            ConfigurationCheck.ThrowIfNull(entry, meter);
            ConfigurationCheck.ThrowIfUnknown(entry, meter.UnknownSettings);
            return new RecordedPower(paths.GetPower(entry, nameof(meter.Path), meter.Path), meter.IsInverted);
        })
    ];

    private static SiteOptions CreateSiteOptions(EnergySite site, BatteryOptions? battery) => new()
    {
        PriorityLevel = site.PriorityLevel,
        BufferLevel = site.BufferLevel,
        BufferStartLevel = site.BufferStartLevel,
        ResidualPower = site.ResidualPower,
        MaximumBatteryChargePower = battery?.MaximumChargePower
    };

    private CircuitInput CreateCircuit(string name, CircuitConfiguration circuit)
    {
        var entry = $"Circuit '{name}'";
        ConfigurationCheck.ThrowIfInvalidName(entry, name);
        ConfigurationCheck.ThrowIfNull(entry, circuit);
        ConfigurationCheck.ThrowIfUnknown(entry, circuit.UnknownSettings);
        return ConfigurationCheck.Create(entry, () => new CircuitInput(
            name, ConfigurationCheck.GetName(circuit.Parent), circuit.MaximumPower, circuit.MaximumCurrent, circuit.IsEnforcedByDevices, UnmanagedPower: 0m)
        {
            PhaseVoltage = manager.Site.Voltage
        });
    }
}
