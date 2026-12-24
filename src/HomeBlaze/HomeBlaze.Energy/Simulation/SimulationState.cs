using System.Collections.Immutable;
using HomeBlaze.Energy.Results.Accumulation;
using HomeBlaze.Energy.Results.Profiles;
using HomeBlaze.Energy.Simulation.Execution;
using HomeBlaze.Energy.Simulation.Execution.RealManager;

namespace HomeBlaze.Energy.Simulation;

/// <summary>
/// Everything a simulation needs to continue at a point in time. Immutable, so a run can be repeated from it. Only valid for a
/// <see cref="SimulationEngine"/> with the same options as the one that created it.
/// </summary>
internal sealed class SimulationState
{
    internal SimulationState(DateTimeOffset startTime, int loadCount)
    {
        StartTime = startTime;
        Time = startTime;
        var variant = VariantState.CreateEmpty(loadCount);
        Variants = [variant, variant, variant];
        Chargers = [.. Enumerable.Repeat(ChargerState.Empty, loadCount)];
        Manager = ManagerState.CreateEmpty(loadCount);
    }

    /// <summary>
    /// Creates the state at a later time of the same simulation.
    /// </summary>
    internal SimulationState(SimulationState previous, DateTimeOffset time)
    {
        StartTime = previous.StartTime;
        Time = time;
        Manager = previous.Manager;
    }

    /// <summary>
    /// Until when the simulation is final. The next timeline has to start here.
    /// </summary>
    public DateTimeOffset Time { get; }

    /// <summary>
    /// Start of the simulation.
    /// </summary>
    internal DateTimeOffset StartTime { get; }

    /// <summary>
    /// The state per <see cref="SimulationVariant"/>.
    /// </summary>
    internal ImmutableArray<VariantState> Variants { get; init; }

    /// <summary>
    /// The recorded state per load.
    /// </summary>
    internal ImmutableArray<ChargerState> Chargers { get; init; }

    /// <summary>
    /// The days until <see cref="Time"/>, the last one only until then. They must not be changed, only clones of them.
    /// </summary>
    internal ImmutableArray<DayAccumulator> Days { get; init; } = [];

    /// <summary>
    /// The sessions that ended until <see cref="Time"/>. They must not be changed.
    /// </summary>
    internal ImmutableArray<SessionAccumulator> Sessions { get; init; } = [];

    /// <summary>
    /// The profiles of the last days until <see cref="Time"/>.
    /// </summary>
    internal ProfileState Profiles { get; init; } = ProfileState.Empty;

    /// <summary>
    /// What the real energy manager did until <see cref="Time"/>.
    /// </summary>
    internal ManagerState Manager { get; init; }
}
