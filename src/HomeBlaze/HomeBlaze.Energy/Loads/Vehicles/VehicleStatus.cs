namespace HomeBlaze.Energy.Loads.Vehicles;

/// <summary>
/// The car that counts as plugged in at a charger, with the charge level that it really has.
/// </summary>
/// <param name="Name">The name of the car in <see cref="ChargerLoad.Vehicles"/>.</param>
/// <param name="Level">The level from 0 to 1, or null when it is not known.</param>
/// <param name="UnknownReason">Why the level is not known, or null when it is.</param>
/// <param name="MeasuredAt">When the car measured the level that this one is based on, or null when it has never reported one. Also there while the level is not known.</param>
/// <param name="ChargedEnergy">The energy in Wh that the charger has delivered since then, 0 without a measured level.</param>
public sealed record VehicleStatus(
    string Name, decimal? Level, VehicleLevelUnknownReason? UnknownReason, DateTimeOffset? MeasuredAt, decimal ChargedEnergy)
{
    /// <summary>
    /// Whether the level is calculated from an older one and the energy since, instead of measured.
    /// </summary>
    public bool IsEstimated => Level is not null && ChargedEnergy > 0m;
}
