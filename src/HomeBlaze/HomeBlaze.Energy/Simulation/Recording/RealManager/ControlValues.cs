using System.Collections.Immutable;

namespace HomeBlaze.Energy.Simulation.Recording.RealManager;

/// <summary>
/// What an energy manager has really done, one value per step.
/// </summary>
/// <param name="IsControlling">1 where the manager controlled the loads, 0 where it did not, and <see cref="double.NaN"/> where this is not known.</param>
/// <param name="Loads">The values per load.</param>
internal sealed record ControlValues(double[] IsControlling, ImmutableArray<LoadControlValues> Loads)
{
    public ControlValues Slice(Range range) => new(IsControlling[range], [.. Loads.Select(load => load.Slice(range))]);
}
