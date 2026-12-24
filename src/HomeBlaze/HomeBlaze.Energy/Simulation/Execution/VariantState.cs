using System.Collections.Immutable;
using HomeBlaze.Energy.Simulation.House;
using HomeBlaze.Energy.Surplus;

namespace HomeBlaze.Energy.Simulation.Execution;

/// <summary>
/// The state of one variant while no car is plugged in.
/// </summary>
/// <param name="House">The virtual house, null before the first covered step.</param>
/// <param name="Reading">Grid and battery of the last covered step, null before the first one and for the recorded variant after a step that is not covered.</param>
/// <param name="Powers">Power in W per load in the last covered step, also of cars that left at its end.</param>
internal sealed record VariantState(VirtualHouse? House, SiteReading? Reading, ImmutableArray<decimal> Powers)
{
    /// <summary>
    /// The state at the start of a simulation.
    /// </summary>
    public static VariantState CreateEmpty(int loadCount) => new(null, null, [.. new decimal[loadCount]]);
}
