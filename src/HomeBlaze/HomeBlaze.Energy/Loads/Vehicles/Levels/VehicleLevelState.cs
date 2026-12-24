namespace HomeBlaze.Energy.Loads.Vehicles.Levels;

/// <summary>
/// What the estimate of one car at one charger carries from cycle to cycle, so that it stays a pure function. Start with an empty state, also
/// when another car is picked.
/// </summary>
internal sealed record VehicleLevelState
{
    /// <summary>The latest reading as the car reported it.</summary>
    public VehicleReading? ReportedReading { get; init; }

    /// <summary>The latest reading, measured at the latest when it was first seen.</summary>
    public VehicleReading? Reading { get; init; }

    /// <summary>When the car was plugged in for which the following values count, or null while none is plugged in.</summary>
    public DateTimeOffset? PluggedInAt { get; init; }

    /// <summary>What the readings since the plug in say about whether the car is the one at the charger.</summary>
    public OtherCarState OtherCar { get; init; } = new();

    /// <summary>Whether the last estimate requested fast power.</summary>
    public bool RequestsFastPower { get; init; }
}
