using System.Collections.Immutable;
using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Simulation.Recording.Sources;

namespace HomeBlaze.Energy.Simulation.Setup;

/// <summary>
/// Creates the loads of a simulation from the configuration of an energy manager.
/// </summary>
internal static class SimulatedLoadFactory
{
    /// <summary>
    /// Creates the simulated loads.
    /// </summary>
    /// <exception cref="EnergyConfigurationException">A setting is invalid.</exception>
    public static ImmutableArray<SimulatedLoad> Create(EnergyManager manager, RecordedPaths paths) =>
        [.. manager.Loads.Select(load => Create(load.Key, load.Value, manager, paths))];

    private static SimulatedLoad Create(string name, FlexibleLoadAdapter load, EnergyManager manager, RecordedPaths paths)
    {
        var entry = $"Load '{name}'";
        ConfigurationCheck.ThrowIfInvalidName(entry, name);
        ConfigurationCheck.ThrowIfNull(entry, load);
        ConfigurationCheck.ThrowIfUnknown(entry, load.UnknownSettings);
        ConfigurationCheck.ThrowIfUnknown($"{entry}, timing", load.Timing?.UnknownSettings);
        ConfigurationCheck.ThrowIfUndefined(entry, nameof(load.Mode), load.Mode);
        ConfigurationCheck.ThrowIfUndefined(entry, nameof(load.WhenNoSurplus), load.WhenNoSurplus);
        if (load.Allowance < 0m)
        {
            throw new EnergyConfigurationException($"{entry}: Allowance must not be below 0.");
        }

        var simulated = ConfigurationCheck.Create(entry, () => load.CreateSimulatedLoad(name, paths, manager.Site.Voltage));
        var timing = ConfigurationCheck.Create("Timing", () => manager.Timing.ApplyTo(simulated.Options));
        return simulated with
        {
            Charger = simulated.Charger with
            {
                Control = new RecordedLoadControl(
                    paths.FindOwn(load, nameof(load.RecordedMode)),
                    paths.FindOwn(load, nameof(load.RequestedPower)),
                    paths.FindOwn(load, nameof(load.ControlReason)),
                    paths.FindOwn(load, nameof(load.RecordedControl)))
            },
            Mode = load.Mode,
            Priority = load.Priority,
            Circuit = ConfigurationCheck.GetName(load.Circuit),
            Allowance = load.Allowance,
            Options = ConfigurationCheck.Create($"{entry}, timing", () => load.Timing?.ApplyTo(timing) ?? timing) with { WhenNoSurplus = load.WhenNoSurplus }
        };
    }
}
