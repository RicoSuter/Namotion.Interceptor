using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Simulation.Recording.Steps;
using HomeBlaze.Energy.Simulation.Setup;
using HomeBlaze.History;
using HomeBlaze.History.Abstractions;

namespace HomeBlaze.Energy.Simulation.Recording.RealManager;

/// <summary>
/// Finds the first recorded mode of each load, which counts for the time before it as well. The present mode only counts when none was ever recorded, so
/// that a change of the mode does not change the results of the past.
/// </summary>
/// <param name="getStores">Gets the history stores.</param>
internal sealed class RecordedModes(Func<IEnumerable<IHistoryStore>> getStores)
{
    // A few, because a value can have been recorded as unknown.
    private const int MaximumPoints = 10;

    private readonly Dictionary<(string Path, DateTimeOffset Start), FlexibleLoadMode> _modes = [];

    /// <summary>
    /// Gets a setup whose loads have the modes that count where history knows none.
    /// </summary>
    /// <param name="setup">The setup with the present modes.</param>
    /// <param name="now">The current time.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    public async Task<SimulationSetup> ApplyAsync(SimulationSetup setup, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var loads = setup.Options.Loads.ToBuilder();
        for (var index = 0; index < loads.Count; index++)
        {
            if (loads[index].Charger.Control?.ModePath is { } path
                && await FindAsync(path, setup.Start, now, cancellationToken).ConfigureAwait(false) is { } mode)
            {
                loads[index] = loads[index].WithMode(mode);
            }
        }

        return setup with { Options = setup.Options with { Loads = loads.MoveToImmutable() } };
    }

    private async Task<FlexibleLoadMode?> FindAsync(string path, DateTimeOffset start, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (_modes.TryGetValue((path, start), out var known))
        {
            return known;
        }

        if (start >= now)
        {
            return null;
        }

        var query = new HistoryQuery(path, start, now, MaxPoints: MaximumPoints);
        var samples = await getStores().QueryHistoryAsync(query, cancellationToken).ConfigureAwait(false);
        foreach (var point in samples.Points)
        {
            if (point.GetEnum<FlexibleLoadMode>() is { } mode)
            {
                _modes[(path, start)] = mode;
                return mode;
            }
        }

        return null;
    }
}
