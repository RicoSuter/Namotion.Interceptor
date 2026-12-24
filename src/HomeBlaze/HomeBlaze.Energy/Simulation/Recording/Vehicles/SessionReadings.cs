using System.Collections.Immutable;
using HomeBlaze.Energy.Loads.Vehicles.Levels;

namespace HomeBlaze.Energy.Simulation.Recording.Vehicles;

/// <summary>
/// What the car of a session has reported, oldest first, and what the charger delivered to it.
/// </summary>
/// <param name="VehicleName">The name of the car.</param>
/// <param name="AtPlugIn">The latest reading from before the plug in, of any age, or null without one.</param>
/// <param name="SincePlugIn">The readings from the plug in to the unplug or the end of the timeline.</param>
/// <param name="ChargeLimits">The levels at which the car stops charging, the last one from before the plug in and every one since.</param>
/// <param name="EnergyUntilFirstReading">The recorded energy in Wh until the first of the readings since the plug in, 0 without one.</param>
/// <param name="EnergySinceLastReading">The recorded energy in Wh since the last of the readings since the plug in, or of the whole session without one.</param>
/// <param name="Energy">The recorded energy in Wh of the whole session.</param>
internal sealed record SessionReadings(
    string VehicleName,
    VehicleReading? AtPlugIn,
    ImmutableArray<VehicleReading> SincePlugIn,
    ImmutableArray<VehicleReading> ChargeLimits,
    decimal EnergyUntilFirstReading,
    decimal EnergySinceLastReading,
    decimal Energy)
{
    /// <summary>
    /// Gets the last known level at which the car stopped charging at a point in time, or null when it was not known yet.
    /// </summary>
    public decimal? GetChargeLimit(DateTimeOffset time)
    {
        decimal? limit = null;
        foreach (var reported in ChargeLimits)
        {
            if (reported.MeasuredAt > time)
            {
                break;
            }

            limit = reported.Level;
        }

        return limit;
    }
}
