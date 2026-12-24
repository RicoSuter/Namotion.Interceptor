namespace HomeBlaze.Energy.Loads.Vehicles.Levels;

/// <summary>
/// The charge level of a car in one cycle, with what it is based on.
/// </summary>
/// <param name="Level">The level from 0 to 1, or null when it is unknown.</param>
/// <param name="UnknownReason">Why the level is unknown, or null when it is known.</param>
/// <param name="ChargedEnergy">The energy in Wh that the charger delivered since <see cref="Reading"/>, including the losses in the car, 0 without a reading.</param>
/// <param name="State">The state for the next cycle.</param>
internal sealed record VehicleLevelEstimate(
    decimal? Level,
    VehicleLevelUnknownReason? UnknownReason,
    decimal ChargedEnergy,
    VehicleLevelState State)
{
    /// <summary>The latest reading, also when the level is unknown, or null when the car has not reported one yet.</summary>
    public VehicleReading? Reading => State.Reading;

    /// <summary>Whether the car needs full power now, whatever the surplus. Always false while no car is plugged in.</summary>
    public bool RequestsFastPower => State.RequestsFastPower;
}
