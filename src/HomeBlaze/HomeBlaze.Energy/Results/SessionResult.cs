namespace HomeBlaze.Energy.Results;

/// <summary>
/// How a car charged while it was plugged in, really and in the simulations.
/// </summary>
/// <param name="LoadId">The identifier of the charger.</param>
/// <param name="PluggedInAt">When the car was plugged in, or the start of the simulation when it already was.</param>
/// <param name="UnpluggedAt">When the car was unplugged, null while the session can still change.</param>
/// <param name="CoveredShare">Share from 0 to 1 of this time that is covered by recorded values.</param>
/// <param name="Real">What really happened.</param>
/// <param name="WithoutManager">The simulation in which the car charges at once.</param>
/// <param name="WithManager">The simulation with the energy manager.</param>
public sealed record SessionResult(
    string LoadId,
    DateTimeOffset PluggedInAt,
    DateTimeOffset? UnpluggedAt,
    decimal CoveredShare,
    SessionCharging Real,
    SessionCharging WithoutManager,
    SessionCharging WithManager)
{
    private const decimal MinimumCoveredShare = 0.9m;

    /// <summary>How long a car that is still plugged in must have stopped charging until it counts as full, because nothing measures it.</summary>
    public static TimeSpan MinimumPauseOfFullCar { get; } = TimeSpan.FromMinutes(30);

    /// <summary>
    /// Share from 0 to 1 of the covered time in which the energy manager controlled the loads. With 0, <see cref="Real"/> is a charging without the manager,
    /// and with 1 one with it. <see cref="WithManager"/> then contains the same power, but its sources are those of the simulated
    /// house. Between them, the manager was switched on or off meanwhile.
    /// </summary>
    public decimal ActiveShare { get; init; }

    /// <summary>
    /// Share from 0 to 1 of the covered time in which another energy manager of the installation controlled the charger. <see cref="Real"/> is then a charging
    /// with the other manager, and <see cref="WithManager"/> is what this one would have done.
    /// </summary>
    public decimal OtherActiveShare { get; init; }

    /// <summary>
    /// The car with its charge level, or null when no car is configured for the load.
    /// </summary>
    public SessionVehicle? Vehicle { get; init; }

    /// <summary>
    /// Whether the simulated manager let the car leave below its minimum level, because there was not enough time or the real car did not charge more
    /// either. False while the car is still plugged in and when its level is not known.
    /// </summary>
    public bool IsBelowMinimumLevel => UnpluggedAt is not null && WithManager.Level < Vehicle?.MinimumLevel;

    /// <summary>
    /// Whether the simulations can still change, because the car is still plugged in. What it wants is then the energy up to its charge
    /// limit. When its level is not known, it is the average energy of the earlier sessions of this load with at least 1 kWh, 10 kWh without any, and
    /// when only the limit is not known, at least the energy up to its minimum level. It is always at least what it got. When it has charged and then
    /// stopped for half an hour, it is full, unless its level is known and clearly below its charge limit.
    /// </summary>
    public bool IsPreliminary => UnpluggedAt is null;

    /// <summary>
    /// Whether so much is not covered that the energy is too low, also in the simulations, because the simulated car wants what the
    /// recording contains.
    /// </summary>
    public bool IsIncomplete => CoveredShare < MinimumCoveredShare;
}
