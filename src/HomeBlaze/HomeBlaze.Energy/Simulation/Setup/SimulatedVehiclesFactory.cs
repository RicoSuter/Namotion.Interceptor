using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Loads.Vehicles;
using HomeBlaze.Energy.Results;
using HomeBlaze.Energy.Simulation.Recording.Sources;
using HomeBlaze.Energy.Simulation.Vehicles;

namespace HomeBlaze.Energy.Simulation.Setup;

/// <summary>
/// Creates the cars of a charger from their configuration.
/// </summary>
internal static class SimulatedVehiclesFactory
{
    /// <param name="loadName">The name of the load.</param>
    /// <param name="entry">The entry of the load in the configuration, for messages.</param>
    /// <param name="vehicles">The cars by name.</param>
    /// <param name="whenUnknown">How a car charges while its level is not known.</param>
    /// <param name="paths">Resolves the paths of the cars.</param>
    /// <returns>The cars, or null when there are none, so that nothing of them is used.</returns>
    /// <exception cref="EnergyConfigurationException">A car is invalid.</exception>
    public static SimulatedVehicles? Create(
        string loadName, string entry, Dictionary<string, VehicleConfiguration> vehicles, WhenUnknown whenUnknown, RecordedPaths paths)
    {
        ConfigurationCheck.ThrowIfUndefined(entry, "WhenUnknown", whenUnknown);
        if (vehicles.Count == 0)
        {
            return null;
        }

        var simulated = new SimulatedVehicles(
            [.. vehicles.Select(vehicle => CreateVehicle(loadName, $"{entry}, car '{vehicle.Key}'", vehicle.Key, vehicle.Value, paths))], whenUnknown);
        if (simulated.Vehicles.GroupBy(vehicle => vehicle.Vehicle.LevelPath).FirstOrDefault(group => group.Count() > 1) is { } same)
        {
            throw new EnergyConfigurationException(
                $"{entry}: the cars '{string.Join("' and '", same.Select(vehicle => vehicle.Vehicle.Name))}' have the same VehiclePath.");
        }

        return simulated;
    }

    private static SimulatedVehicle CreateVehicle(
        string loadName, string entry, string name, VehicleConfiguration vehicle, RecordedPaths paths)
    {
        ConfigurationCheck.ThrowIfNull(entry, vehicle);
        ConfigurationCheck.ThrowIfInvalidName(entry, name);
        ConfigurationCheck.ThrowIfUnknown(entry, vehicle.UnknownSettings);
        var capacity = ConfigurationCheck.GetRequired(entry, nameof(vehicle.Capacity), vehicle.Capacity) * EnergyCost.WattHoursPerKilowattHour;
        var (levelPath, limitPath, isPluggedInPath, isChargingPath) = paths.GetVehicle(entry, vehicle.VehiclePath);
        var recorded = new RecordedVehicle(loadName, name, levelPath, limitPath, isPluggedInPath, isChargingPath);
        return ConfigurationCheck.Create(entry, () => new SimulatedVehicle(recorded, capacity, vehicle.Efficiency, vehicle.MinimumLevel));
    }
}
