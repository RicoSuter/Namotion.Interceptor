namespace HomeBlaze.Energy.Loads.Vehicles;

/// <summary>
/// Why the charge level of a car is unknown.
/// </summary>
public enum VehicleLevelUnknownReason
{
    /// <summary>The car has not reported a level yet.</summary>
    NoReading,

    /// <summary>The car was unplugged after the latest reading, so it can have been driven since.</summary>
    UnpluggedSinceReading,

    /// <summary>More energy was charged since the latest reading than fits into the battery.</summary>
    TooMuchEnergy,

    /// <summary>
    /// The level of the car did not follow the charged energy, so another car is plugged in at the charger. Known again when the level catches up.
    /// </summary>
    OtherCar,

    /// <summary>
    /// The car reported that it is not plugged in, so another car is plugged in at the charger. Known again when the car reports a plug.
    /// </summary>
    NotPluggedIn
}
