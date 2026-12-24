using System.Collections.Immutable;
using HomeBlaze.Energy.Results.Accumulation;

namespace HomeBlaze.Energy.Simulation.Execution;

/// <summary>
/// The recorded power of a charger around a point in time that a <see cref="SessionTracker"/> still has to assign.
/// </summary>
/// <param name="LateUntil">Until when recorded power still belongs to the last session, null without one.</param>
/// <param name="EarlySteps">Steps with power after the last session, which belong to the next one when it starts soon.</param>
internal sealed record ChargerState(DateTimeOffset? LateUntil, ImmutableArray<LoadStep> EarlySteps)
{
    /// <summary>
    /// The state at the start of a simulation.
    /// </summary>
    public static ChargerState Empty { get; } = new(null, []);
}
