namespace HomeBlaze.Energy.Results;

/// <summary>
/// The results of a local day. There is no saving per day, because what the battery and the cars have or lack at the end of a single day says
/// nothing: a car that needs energy charges on another one.
/// </summary>
/// <param name="Date">The day.</param>
/// <param name="CoveredShare">Share from 0 to 1 of the simulated time of the day that is covered by recorded values. Only this time counts.</param>
/// <param name="IsPreliminary">Whether a car that is still plugged in arrived on this day or before it, so the simulations can still change.</param>
/// <param name="Real">What really happened.</param>
/// <param name="WithoutManager">The simulation in which every car charges at once.</param>
/// <param name="WithManager">
/// The simulation with the energy manager. While the manager was really active, its cars charge as the real ones, but its battery and its grid are still
/// simulated. So it is close to <paramref name="Real"/> and not the same.
/// </param>
public sealed record DayResult(
    DateOnly Date,
    decimal CoveredShare,
    bool IsPreliminary,
    EnergyTotals Real,
    EnergyTotals WithoutManager,
    EnergyTotals WithManager)
{
    /// <summary>
    /// Share from 0 to 1 of the covered time in which the energy manager controlled the loads. With 0, <see cref="Real"/> is a house without the manager,
    /// and with 1 one with it. Between them, the manager was switched on or off on this day, see <see cref="SimulationComparison.ActivePeriods"/>.
    /// </summary>
    public decimal ActiveShare { get; init; }

    /// <summary>
    /// Share from 0 to 1 of the covered time in which another energy manager of the installation controlled at least one of the chargers. <see cref="Real"/>
    /// is then a house with the other manager, and <see cref="WithManager"/> is what this one would have done.
    /// </summary>
    public decimal OtherActiveShare { get; init; }

    /// <summary>
    /// What the simulation makes of the real house. The closer to <see cref="Real"/>, the more reliable it is. On a day without any manager it is
    /// <see cref="WithoutManager"/>. On a day on which this or another one was active, it is a house whose cars charge exactly as the real ones, without totals per load.
    /// </summary>
    public EnergyTotals Reference { get => field ?? WithoutManager; init; }
}
