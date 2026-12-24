namespace HomeBlaze.Energy.Loads.Vehicles.Levels;

/// <summary>
/// What the readings since the plug in say about whether the car is the one at the charger. Starts empty with every plug in.
/// </summary>
internal sealed record OtherCarState
{
    /// <summary>The level of the first reading since the plug in, or null before it.</summary>
    public decimal? FirstLevel { get; init; }

    /// <summary>The energy in Wh that the charger delivered between that reading and the latest one, only while it charged.</summary>
    public decimal ChargedEnergy { get; init; }

    /// <summary>How much the level rose between these readings, without what it lost while nothing was charged, and at most what the energy explains. Negative when it fell.</summary>
    public decimal Rise { get; init; }

    /// <summary>Since when the car has reported that it is not plugged in, at the earliest since it must have been, or null when it did not or reported a plug again.</summary>
    public DateTimeOffset? NotPluggedInSince { get; init; }

    /// <summary>Whether the level did not follow the charged energy and has not caught up since.</summary>
    public bool IsLevelOfOtherCar { get; init; }
}
