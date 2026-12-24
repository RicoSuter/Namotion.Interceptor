using System.Collections.Immutable;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Results.RealManager;

namespace HomeBlaze.Energy.Simulation.Execution.RealManager;

/// <summary>
/// What a <see cref="ManagerTracker"/> needs to continue at a point in time.
/// </summary>
/// <param name="IsActive">Whether the manager controlled the loads, as far as it was last known.</param>
/// <param name="IsPeriodOpen">Whether the last one of the periods goes on.</param>
/// <param name="IsSteeredByOther">Whether another manager controlled each load, as far as it was last known.</param>
/// <param name="Modes">The last known mode of each load, null when none is known yet.</param>
/// <param name="Periods">The times in which the manager was active.</param>
internal sealed record ManagerState(
    bool IsActive,
    bool IsPeriodOpen,
    ImmutableArray<bool> IsSteeredByOther,
    ImmutableArray<FlexibleLoadMode?> Modes,
    ImmutableArray<ActivePeriod> Periods)
{
    /// <summary>
    /// The state at the start of a simulation.
    /// </summary>
    public static ManagerState CreateEmpty(int loadCount) => new(false, false, [.. new bool[loadCount]], [.. new FlexibleLoadMode?[loadCount]], []);
}
