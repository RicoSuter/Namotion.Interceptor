using HomeBlaze.Energy.Tariffs;

namespace HomeBlaze.Energy.Results.Accumulation;

/// <summary>
/// What is the same in all variants of a covered step.
/// </summary>
/// <param name="Start">Start of the step.</param>
/// <param name="Duration">The length of the step.</param>
/// <param name="Price">The price during the step.</param>
/// <param name="BaseLoad">Power in W that the house consumes without the loads.</param>
internal readonly record struct CoveredStep(DateTimeOffset Start, TimeSpan Duration, EnergyPrice Price, decimal BaseLoad);
