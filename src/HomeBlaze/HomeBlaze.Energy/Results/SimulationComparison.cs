using System.Collections.Immutable;
using HomeBlaze.Energy.Results.Profiles;
using HomeBlaze.Energy.Results.RealManager;

namespace HomeBlaze.Energy.Results;

/// <summary>
/// Compares a house with the energy manager to the same house in which every car charges at once, and to what really happened. All three
/// count exactly the same covered time.
/// </summary>
/// <param name="From">Start of the simulated time.</param>
/// <param name="To">End of the simulated time.</param>
/// <param name="CoveredShare">Share from 0 to 1 of this time that is covered by recorded values.</param>
/// <param name="CoveredFrom">
/// When all values were recorded for the first time, null when they never were. The time before it makes <paramref name="CoveredShare"/> low in a
/// new installation, although nothing is wrong.
/// </param>
/// <param name="AverageImportPrice">The average over the covered time of the import price per kWh, 0 when nothing is covered.</param>
/// <param name="Real">What really happened.</param>
/// <param name="WithoutManager">The simulation in which every car charges at once.</param>
/// <param name="WithManager">
/// The simulation with the energy manager. Its cars charge as the real ones in the <see cref="ActivePeriods"/>, but its battery and its grid are still
/// simulated. So it is close to <paramref name="Real"/> and not the same, and the saving does not jump when the manager is switched on.
/// </param>
/// <param name="NegativeConsumption">
/// The base load that had to be raised to 0 because it was negative, as a share of the consumption. More than a few percent mean that a meter is
/// missing or has the wrong sign. 1 when there is no consumption left.
/// </param>
/// <param name="NegativePvEnergy">
/// The PV energy that had to be raised to 0 because it was negative, as a share of the PV energy. Clearly more than a tenth means that a
/// production meter or a battery has the wrong sign. 1 when there is no PV energy left.
/// </param>
/// <param name="Days">The results per local day.</param>
/// <param name="Sessions">The sessions of all cars in the order of their plug in.</param>
/// <param name="DayProfiles">
/// The course of the last 31 days, in their order. The last one ends at <paramref name="To"/>. These 31 days are the only limit of their
/// <see cref="LoadProfile.Periods"/>.
/// </param>
public sealed record SimulationComparison(
    DateTimeOffset From,
    DateTimeOffset To,
    decimal CoveredShare,
    DateTimeOffset? CoveredFrom,
    decimal AverageImportPrice,
    EnergyTotals Real,
    EnergyTotals WithoutManager,
    EnergyTotals WithManager,
    decimal NegativeConsumption,
    decimal NegativePvEnergy,
    ImmutableArray<DayResult> Days,
    ImmutableArray<SessionResult> Sessions,
    ImmutableArray<DayProfile> DayProfiles)
{
    /// <summary>
    /// The times in which the energy manager controlled the loads, in their order. In these times, the cars of <see cref="WithManager"/> charge as they
    /// really did, and <see cref="Real"/> is a house with the manager. Empty when the manager only simulated.
    /// </summary>
    public ImmutableArray<ActivePeriod> ActivePeriods { get; init; } = [];

    /// <summary>
    /// Whether the simulations can still change, because a car is still plugged in. See <see cref="SessionResult.IsPreliminary"/>.
    /// </summary>
    public bool IsPreliminary => Sessions.Any(session => session.IsPreliminary);

    /// <summary>
    /// The share from 0 to 1 of the sessions at loads with configured cars in which the charge level of the car is known. In the others the manager
    /// does what is configured for an unknown level. Null without such a session.
    /// </summary>
    public decimal? KnownLevelShare => LevelSessionCount > 0 ? KnownLevelCount / (decimal)LevelSessionCount : null;

    /// <summary>
    /// The number of sessions at loads with configured cars.
    /// </summary>
    public int LevelSessionCount => Sessions.Count(session => session.Vehicle is not null);

    /// <summary>
    /// The number of these sessions in which the charge level of the car is known.
    /// </summary>
    public int KnownLevelCount => Sessions.Count(session => session.Vehicle?.LevelAtPlugIn is not null);

    /// <summary>
    /// What the house costs less with the energy manager, before the corrections of <see cref="Saving"/>.
    /// </summary>
    public decimal CostDifference => WithoutManager.Cost - WithManager.Cost;

    /// <summary>
    /// The value of the energy that the battery stores at the end more with the manager than without it, below 0 when it is less.
    /// </summary>
    public decimal BatteryValue => EnergyCost.Calculate(WithManager.BatteryChange - WithoutManager.BatteryChange, AverageImportPrice);

    /// <summary>
    /// Energy in Wh that the cars are missing with the manager more than without it.
    /// </summary>
    public decimal MissingEnergy => WithManager.MissingEnergy - WithoutManager.MissingEnergy;

    /// <summary>
    /// What <see cref="MissingEnergy"/> costs, because the cars need it some other time.
    /// </summary>
    public decimal MissingEnergyValue => EnergyCost.Calculate(MissingEnergy, AverageImportPrice);

    /// <summary>
    /// What the energy manager saves, in the currency of the tariff and not rounded: <see cref="CostDifference"/> plus <see cref="BatteryValue"/>
    /// minus <see cref="MissingEnergyValue"/>, both valued at <see cref="AverageImportPrice"/>. So neither an emptied battery nor a car that does
    /// not charge counts as a saving.
    /// </summary>
    public decimal Saving => CostDifference + BatteryValue - MissingEnergyValue;
}
