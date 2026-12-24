using System.Collections.Immutable;
using HomeBlaze.Energy.Results;

namespace HomeBlaze.Energy.Simulation;

/// <summary>
/// The result of one <see cref="SimulationEngine.Run"/>.
/// </summary>
/// <param name="Checkpoint">
/// Where the next run continues, with a timeline from <see cref="SimulationState.Time"/>. It lies before the end of the timeline while a car
/// is plugged in, because what this car wants can still change.
/// </param>
/// <param name="Results">The results from the start of the simulation to the end of the timeline.</param>
/// <param name="Loads">What every load does in the last covered step of the timeline, empty without one.</param>
/// <param name="OpenSessions">The sessions of the cars that are still plugged in at the end of the timeline.</param>
internal sealed record SimulationUpdate(
    SimulationState Checkpoint, SimulationComparison Results, ImmutableArray<SimulatedLoadStatus> Loads, ImmutableArray<OpenSession> OpenSessions);
