using HomeBlaze.Energy.Allocation;
using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Simulation.Execution;
using HomeBlaze.Energy.Simulation.Recording;
using HomeBlaze.Energy.Surplus;

namespace HomeBlaze.Energy.Simulation;

/// <summary>
/// Replays recorded days in a virtual house, once with cars that charge at once and once with the energy manager, and compares both with what
/// really happened. The result does not depend on how the time is cut into runs.
/// </summary>
internal sealed class SimulationEngine
{
    private readonly SimulationOptions _options;

    /// <exception cref="ArgumentException">
    /// Two loads have the same identifier, two circuits have the same name, the circuit of a load or the parent of a circuit is unknown, or a
    /// circuit is its own parent, also through others.
    /// </exception>
    public SimulationEngine(SimulationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options with
        {
            Loads = options.Loads.IsDefault ? [] : options.Loads,
            Circuits = options.Circuits.IsDefault ? [] : options.Circuits
        };

        // The allocation checks the loads and circuits in every cycle, but an invalid configuration should not need a first car to show.
        var loads = _options.Loads.Select(load => load.CreateInput(load.Mode, isReady: false, power: 0m, new LoadState()));
        Allocator.Allocate(DateTimeOffset.UnixEpoch, new SurplusResult(0m, BatteryRule.NoBattery), [.. loads], _options.Circuits);
    }

    /// <summary>
    /// Creates the state at the start of a simulation. The first recorded battery level is the one that both simulated houses start with.
    /// </summary>
    /// <param name="startTime">Start of the first timeline.</param>
    public SimulationState Start(DateTimeOffset startTime) => new(startTime.ToUniversalTime(), _options.Loads.Length);

    /// <summary>
    /// Continues a simulation to the end of a timeline.
    /// </summary>
    /// <param name="state">The state from <see cref="Start"/> or the <see cref="SimulationUpdate.Checkpoint"/> of the run before.</param>
    /// <param name="timeline">The recorded values from <see cref="SimulationState.Time"/>.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <exception cref="ArgumentException">
    /// The timeline does not start at the time of the state, or its chargers are not those of the loads in the same order.
    /// </exception>
    public SimulationUpdate Run(SimulationState state, HouseTimeline timeline, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(timeline);

        if (timeline.From != state.Time)
        {
            throw new ArgumentException($"The timeline starts at {timeline.From:O} instead of {state.Time:O}.", nameof(timeline));
        }

        var loadIds = _options.Loads.Select(load => load.Charger.Id);
        if (!timeline.ChargerIds.SequenceEqual(loadIds, StringComparer.Ordinal))
        {
            throw new ArgumentException(
                $"The timeline has the chargers '{string.Join("', '", timeline.ChargerIds)}' instead of '{string.Join("', '", loadIds)}'.",
                nameof(timeline));
        }

        return new SimulationRun(_options, state, timeline).Execute(cancellationToken);
    }
}
