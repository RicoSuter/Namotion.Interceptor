using HomeBlaze.Energy.Simulation.House;

namespace HomeBlaze.Energy.Results;

/// <summary>
/// How a car charged in a session.
/// </summary>
/// <param name="StartedAt">Start of the first step with at least 500 W, null without one.</param>
/// <param name="EndedAt">End of the last step with at least 500 W, null without one and while the car still charges at the end of the simulated time.</param>
/// <param name="Energy">The energy by source.</param>
/// <param name="Cost">The cost of the energy by source.</param>
/// <param name="MissingEnergy">
/// Energy in Wh that the car wanted but did not get in the simulation, 0 for the recorded charging. While the car is still plugged in at the end of
/// the simulated time, this is what it lacks so far.
/// </param>
public sealed record SessionCharging(
    DateTimeOffset? StartedAt,
    DateTimeOffset? EndedAt,
    EnergySplit Energy,
    EnergyCost Cost,
    decimal MissingEnergy)
{
    /// <summary>
    /// The charge level of the car from 0 to 1 when it was unplugged, or at the end of the simulated time while it is still plugged in. Calculated
    /// from the level at the plug in and the energy, also for the recorded charging. Null when the level is not known.
    /// </summary>
    public decimal? Level { get; init; }
}
