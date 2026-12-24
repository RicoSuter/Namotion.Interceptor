using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Results.Accumulation;
using HomeBlaze.Energy.Simulation.House;

namespace HomeBlaze.Energy.Results.Profiles;

/// <summary>
/// A time of a day in which a car charges in the same way, or is plugged in without charging. A new period begins when the charging starts or
/// stops, when another car is plugged in, at midnight, after a gap in the recorded values, when the energy manager is switched on or off (in every variant, see <see cref="SimulationComparison.ActivePeriods"/>), and when it has another reason. Without
/// a reason it also begins when the power changes by more than a tenth after at least 5 minutes.
/// </summary>
/// <param name="From">Start of the first step.</param>
/// <param name="To">End of the last step.</param>
/// <param name="Reason">
/// Why the energy manager let the load charge or wait. Null without it, and in <see cref="SimulationComparison.Real"/> while it was not active or the load
/// ran by itself. A <see cref="LoadReasonKind.StoppingSoon"/> while the load charges, or a <see cref="LoadReasonKind.StartingSoon"/> while it waits for
/// surplus, is no other reason, because in unsteady sun it comes and goes nearly every minute.
/// </param>
/// <param name="MinimumPower">
/// The lowest power in W. The first and the last step count only when there are no others, because the load can start or stop within them.
/// </param>
/// <param name="MaximumPower">The highest power in W of the same steps.</param>
/// <param name="Energy">The energy by source.</param>
/// <param name="PvCost">What the energy from the PV would have earned in the grid, in the currency of the tariff and not rounded.</param>
/// <param name="GridCost">The energy from the grid at the import price at the time.</param>
public sealed record LoadPeriod(
    DateTimeOffset From,
    DateTimeOffset To,
    LoadReasonKind? Reason,
    decimal MinimumPower,
    decimal MaximumPower,
    EnergySplit Energy,
    decimal PvCost,
    decimal GridCost)
{
    /// <summary>
    /// The charge level of the car from 0 to 1 at the start, or null when it is not known. Calculated as for <see cref="SessionCharging.Level"/>.
    /// </summary>
    public decimal? LevelBefore { get; init; }

    /// <summary>
    /// The charge level of the car from 0 to 1 at the end, or null when it is not known.
    /// </summary>
    public decimal? LevelAfter { get; init; }

    /// <summary>
    /// Whether the car charges. Below 500 W it does not, as for <see cref="SessionCharging.StartedAt"/>.
    /// </summary>
    public bool IsCharging => LoadStep.IsChargingPower(MaximumPower);

    /// <summary>
    /// Gets the cost of the energy by source.
    /// </summary>
    /// <param name="averageImportPrice">The <see cref="SimulationComparison.AverageImportPrice"/>, at which the energy from the battery counts.</param>
    public EnergyCost GetCost(decimal averageImportPrice) =>
        new(PvCost, EnergyCost.Calculate(Energy.FromBattery, averageImportPrice), GridCost);
}
