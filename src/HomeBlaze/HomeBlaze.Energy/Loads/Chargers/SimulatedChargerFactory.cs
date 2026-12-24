using System.Globalization;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Simulation;
using HomeBlaze.Energy.Simulation.Recording.Sources;
using HomeBlaze.Energy.Simulation.Setup;

namespace HomeBlaze.Energy.Loads.Chargers;

/// <summary>
/// Creates the simulated counterpart of a vehicle charger.
/// </summary>
internal static class SimulatedChargerFactory
{
    /// <summary>
    /// Creates the load with the settings that only a charger has.
    /// </summary>
    /// <param name="name">The name of the load.</param>
    /// <param name="load">The load.</param>
    /// <param name="paths">Resolves the paths.</param>
    /// <param name="voltage">The voltage of a phase in V.</param>
    /// <exception cref="EnergyConfigurationException">A setting is invalid.</exception>
    public static SimulatedLoad Create(string name, ChargerLoad load, RecordedPaths paths, decimal voltage)
    {
        var entry = $"Load '{name}'";
        var (powerPath, isPluggedInPath, charger) = paths.GetCharger(entry, load.ChargerPath);
        var limits = load.UpdateLimits(charger);
        Validate(entry, load, limits);
        var vehicles = SimulatedVehiclesFactory.Create(name, entry, load.Vehicles, load.WhenUnknown, paths);
        return SimulatedLoad.Create(
            // The phases belong to a car, so without cars the simulation does not use them.
            new RecordedCharger(name, powerPath, isPluggedInPath, load.ReportingDelay) { PhasesPath = vehicles is null ? null : paths.FindPhases(charger) },
            limits.Phases ?? load.Phases,
            load.GetMaximumCurrent(limits),
            voltage,
            limits.LowestCurrent) with
        {
            Vehicles = vehicles
        };
    }

    private static void Validate(string entry, ChargerLoad load, ChargerLimits limits)
    {
        if (load.Phases is not (1 or 3))
        {
            throw new EnergyConfigurationException($"{entry}: Phases is {load.Phases}. It must be 1 or 3.");
        }

        if (load.MaximumCurrent < limits.LowestCurrent)
        {
            throw new EnergyConfigurationException(string.Create(
                CultureInfo.InvariantCulture,
                $"{entry}: MaximumCurrent is {load.MaximumCurrent}. It must be at least {limits.LowestCurrent:0.##} A."));
        }

        if (load.ReportingDelay < TimeSpan.Zero || load.ReportingDelay > ChargerLoad.MaximumReportingDelay)
        {
            throw new EnergyConfigurationException($"{entry}: ReportingDelay is {load.ReportingDelay}. It must be from zero to one hour.");
        }
    }
}
