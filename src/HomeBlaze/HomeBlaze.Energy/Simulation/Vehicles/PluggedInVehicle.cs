using HomeBlaze.Energy.Loads.Vehicles.Levels;
using HomeBlaze.Energy.Simulation.Recording;
using HomeBlaze.Energy.Simulation.Recording.Vehicles;

namespace HomeBlaze.Energy.Simulation.Vehicles;

/// <summary>
/// The car of a session, and the charge level it has really, whether a manager knows it or not.
/// </summary>
/// <param name="Vehicle">The car, or null when it is not clear which one it is.</param>
/// <param name="LevelAtPlugIn">The level from 0 to 1 at the plug in, or null when it is not known or the recorded energy of the whole session does not fit to it.</param>
/// <param name="ReportedLevelAtPlugIn">
/// The same level also when the recorded energy does not fit to it. A manager acts on it, because it does not know yet what the session brings.
/// </param>
/// <param name="ChargeLimit">The last known level from 0 to 1 at which the car stops charging, or null when it is not known.</param>
/// <param name="HighestChargeLimit">The highest of these levels during the session, 1 when none is known.</param>
internal sealed record PluggedInVehicle(
    SimulatedVehicle? Vehicle, decimal? LevelAtPlugIn, decimal? ReportedLevelAtPlugIn, decimal? ChargeLimit, decimal HighestChargeLimit)
{
    // Of the level and of the energy together. A larger difference shows that another car was plugged in.
    private const decimal MaximumLevelError = 0.05m;

    // What no car stops below by itself, for one that does not tell its limit.
    private const decimal LowestChargeLimit = 0.5m;

    /// <summary>
    /// Whether the real car has a known level that is clearly below the one at which it stops charging by itself, so that it is not full when it does not charge.
    /// The level is the one of its last reading with the energy since, because an error of the size of its battery adds up from the plug in on.
    /// </summary>
    public bool IsReallyBelowLimit { get; private init; }

    /// <summary>
    /// Finds the car of a session.
    /// </summary>
    /// <param name="vehicles">The cars of the charger.</param>
    /// <param name="session">The session.</param>
    /// <param name="unpluggedAt">When the car before was unplugged. What was measured before is outdated, because the car can have been driven since.</param>
    public static PluggedInVehicle Create(SimulatedVehicles vehicles, ChargingSession session, DateTimeOffset unpluggedAt)
    {
        if (session.Readings is not { } readings)
        {
            return new PluggedInVehicle(null, null, null, null, 1m);
        }

        var vehicle = vehicles.Vehicles.Single(candidate => candidate.Vehicle.Name == readings.VehicleName);
        var highestLimit = readings.ChargeLimits.Select(limit => limit.Level).DefaultIfEmpty(1m).Max();
        var level = FindLevelAtPlugIn(vehicle, readings, unpluggedAt);

        // A car that came with more than its limit can keep it, but not charge.
        var isPossible = level + GetRise(vehicle, readings.Energy) <= Math.Max(level ?? 0m, highestLimit) + MaximumLevelError;
        var limit = readings.ChargeLimits.LastOrDefault()?.Level;
        var lastLevel = readings.SincePlugIn.IsEmpty ? level : readings.SincePlugIn[^1].Level;
        return new PluggedInVehicle(vehicle, isPossible ? level : null, level, limit, highestLimit)
        {
            IsReallyBelowLimit = isPossible && lastLevel + GetRise(vehicle, readings.EnergySinceLastReading) < (limit ?? LowestChargeLimit) - MaximumLevelError
        };
    }

    /// <summary>
    /// Gets the level from 0 to 1 after the charger has delivered an energy in Wh since the plug in, or null when it is not known.
    /// </summary>
    public decimal? GetLevel(decimal chargedEnergy) => LevelAtPlugIn is { } level ? GetLevel(level, chargedEnergy) : null;

    /// <summary>
    /// Gets the level from 0 to 1 that the car has after it had another level and the charger has delivered an energy in Wh.
    /// </summary>
    public decimal GetLevel(decimal level, decimal chargedEnergy) => Vehicle is null
        ? level
        : VehicleLevelEstimator.GetLevel(level, GetRise(Vehicle, chargedEnergy), HighestChargeLimit);

    /// <summary>
    /// Gets the energy in Wh that the charger has to deliver from the plug in on until the car has a level, 0 when it already has it, or null when
    /// its level is not known.
    /// </summary>
    public decimal? GetEnergyUntil(decimal level) => Vehicle is not null && LevelAtPlugIn is { } levelAtPlugIn
        ? Math.Max(0m, level - levelAtPlugIn) * Vehicle.Capacity / Vehicle.Efficiency
        : null;

    // The first reading since the plug in is the best one, because the car can have been driven after the one before.
    private static decimal? FindLevelAtPlugIn(SimulatedVehicle vehicle, SessionReadings readings, DateTimeOffset unpluggedAt)
    {
        if (!readings.SincePlugIn.IsEmpty)
        {
            var level = readings.SincePlugIn[0].Level - GetRise(vehicle, readings.EnergyUntilFirstReading);
            return level >= -MaximumLevelError ? Math.Max(0m, level) : null;
        }

        return readings.AtPlugIn is { } reading && reading.MeasuredAt >= unpluggedAt ? reading.Level : null;
    }

    private static decimal GetRise(SimulatedVehicle vehicle, decimal energy) => energy * vehicle.Efficiency / vehicle.Capacity;
}
