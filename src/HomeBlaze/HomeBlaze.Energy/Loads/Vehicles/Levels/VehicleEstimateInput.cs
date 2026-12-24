namespace HomeBlaze.Energy.Loads.Vehicles.Levels;

/// <summary>
/// What the estimate needs to know about one car at one charger in one cycle.
/// </summary>
internal sealed record VehicleEstimateInput
{
    /// <summary>The time of the cycle.</summary>
    public required DateTimeOffset Now { get; init; }

    /// <summary>
    /// The latest reading of the car, or null when it reports none now. The one before then still counts. A time after <see cref="Now"/>
    /// counts as the time of the cycle in which the reading is first seen.
    /// </summary>
    public required VehicleReading? Reading { get; init; }

    /// <summary>When the car was plugged in at this charger, or null while none is plugged in.</summary>
    public required DateTimeOffset? PluggedInAt { get; init; }

    /// <summary>
    /// When a car was last unplugged at this charger, or null when that is not known. A reading of any age counts then.
    /// </summary>
    public required DateTimeOffset? UnpluggedAt { get; init; }

    /// <summary>
    /// The longest time after which a plug in or an unplugging is known from the charger, from zero to one hour. Another value throws an
    /// <see cref="ArgumentOutOfRangeException"/>.
    /// </summary>
    public required TimeSpan ReportingDelay
    {
        get;
        init => field = value >= TimeSpan.Zero && value <= TimeSpan.FromHours(1)
            ? value
            : throw new ArgumentOutOfRangeException(nameof(ReportingDelay), value, "The reporting delay must be from zero to one hour.");
    }

    /// <summary>
    /// Returns the energy in Wh that the charger delivered from the given time until <see cref="Now"/>, including the losses in the car.
    /// The given time is never after <see cref="Now"/>, but can be before the car was plugged in.
    /// </summary>
    public required Func<DateTimeOffset, decimal> GetChargedEnergySince { get; init; }

    /// <summary>The capacity of the battery of the car in Wh, above 0. Another value throws an <see cref="ArgumentOutOfRangeException"/>.</summary>
    public required decimal Capacity
    {
        get;
        init => field = value > 0m
            ? value
            : throw new ArgumentOutOfRangeException(nameof(Capacity), value, "The capacity must be above 0.");
    }

    /// <summary>
    /// The share of the charged energy that reaches the battery, above 0 and at most 1. Another value throws an <see cref="ArgumentOutOfRangeException"/>.
    /// </summary>
    public decimal Efficiency
    {
        get;
        init => field = value is > 0m and <= 1m
            ? value
            : throw new ArgumentOutOfRangeException(nameof(Efficiency), value, "The efficiency must be above 0 and at most 1.");
    } = 0.9m;

    /// <summary>
    /// The level from 0 to 1 at which the car stops charging, or null when it does not report one. Another value throws an
    /// <see cref="ArgumentOutOfRangeException"/>.
    /// </summary>
    public required decimal? ChargeLimit
    {
        get;
        init => field = value is null or (>= 0m and <= 1m)
            ? value
            : throw new ArgumentOutOfRangeException(nameof(ChargeLimit), value, "The charge limit must be from 0 to 1.");
    }

    /// <summary>
    /// The level from 0 to 1 below which the car charges at once at full power. Another value throws an <see cref="ArgumentOutOfRangeException"/>.
    /// </summary>
    public required decimal MinimumLevel
    {
        get;
        init => field = value is >= 0m and <= 1m
            ? value
            : throw new ArgumentOutOfRangeException(nameof(MinimumLevel), value, "The minimum level must be from 0 to 1.");
    }

    /// <summary>How the car charges while its level is unknown.</summary>
    public required WhenUnknown WhenUnknown { get; init; }

    /// <summary>The state of the last estimate, or an empty state for a new car.</summary>
    public required VehicleLevelState State { get; init; }
}
