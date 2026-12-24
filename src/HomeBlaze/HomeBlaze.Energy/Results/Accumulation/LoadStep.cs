using HomeBlaze.Energy.Simulation.House;
using HomeBlaze.Energy.Simulation.Recording;
using HomeBlaze.Energy.Tariffs;

namespace HomeBlaze.Energy.Results.Accumulation;

/// <summary>
/// What a load drew in one step.
/// </summary>
/// <param name="Start">Start of the step.</param>
/// <param name="Duration">The length of the step.</param>
/// <param name="Power">Power in W.</param>
/// <param name="Energy">The energy by source.</param>
/// <param name="Price">The price during the step.</param>
internal readonly record struct LoadStep(DateTimeOffset Start, TimeSpan Duration, decimal Power, EnergySplit Energy, EnergyPrice Price)
{
    /// <summary>
    /// The charge level of the car from 0 to 1 at the start of the step, or null when it is not known.
    /// </summary>
    public decimal? LevelBefore { get; init; }

    /// <summary>
    /// The charge level of the car from 0 to 1 at the end of the step, or null when it is not known.
    /// </summary>
    public decimal? LevelAfter { get; init; }

    /// <summary>
    /// What the energy from the PV would have earned in the grid.
    /// </summary>
    public decimal PvCost => EnergyCost.Calculate(Energy.FromPv, Price.Export);

    /// <summary>
    /// What the energy from the grid costs.
    /// </summary>
    public decimal GridCost => EnergyCost.Calculate(Energy.FromGrid, Price.Import);

    /// <summary>
    /// Whether the power is high enough to count as charging, by the same limit as for the recorded sessions.
    /// </summary>
    public bool IsCharging => IsChargingPower(Power);

    public static bool IsChargingPower(decimal power) => power >= (decimal)BaseLoadCalculator.MinimumPowerChange;
}
