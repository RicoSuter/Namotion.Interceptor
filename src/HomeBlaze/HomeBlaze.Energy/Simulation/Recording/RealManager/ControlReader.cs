using System.Collections.Immutable;
using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Simulation.Recording.Sources;

namespace HomeBlaze.Energy.Simulation.Recording.RealManager;

/// <summary>
/// Reads what the energy manager, and others with the same chargers, have really done.
/// </summary>
/// <param name="series">Reads the history.</param>
/// <param name="count">The number of steps of the series.</param>
internal sealed class ControlReader(RecordedSeries series, int count)
{
    // Another manager can have several of the chargers.
    private readonly Dictionary<string, double[]> _isControlling = new(StringComparer.Ordinal);

    /// <summary>
    /// Reads the values of all steps.
    /// </summary>
    /// <param name="sources">Where the values are in the history.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The values, or null when no path is used.</returns>
    public async Task<ControlValues?> ReadAsync(RecordedSources sources, CancellationToken cancellationToken)
    {
        if (sources.IsControllingPath is null && sources.OtherManagers.IsEmpty && sources.Chargers.All(charger => charger.Control is null))
        {
            return null;
        }

        var isControlling = await ReadAsync(sources.IsControllingPath, cancellationToken).ConfigureAwait(false);
        var loads = ImmutableArray.CreateBuilder<LoadControlValues>(sources.Chargers.Length);
        foreach (var charger in sources.Chargers)
        {
            var modes = await ReadNamesAsync<FlexibleLoadMode>(charger.Control?.ModePath, cancellationToken).ConfigureAwait(false);
            var values = new LoadControlValues(modes, CreateUnknown(), CreateUnknown(), CreateUnknown(), new bool[count]);
            await AddRequestsAsync(values, isControlling, charger.Control, cancellationToken).ConfigureAwait(false);
            foreach (var other in sources.OtherManagers.Where(other => other.LoadId == charger.Id))
            {
                await AddOtherAsync(values, isControlling, other, cancellationToken).ConfigureAwait(false);
            }

            loads.Add(values);
        }

        return new ControlValues(isControlling, loads.MoveToImmutable());
    }

    // Only one manager steers a charger at a time. This one comes first, because its control can end a moment before the other one begins.
    private async Task AddOtherAsync(LoadControlValues values, double[] isControlling, RecordedSteering other, CancellationToken cancellationToken)
    {
        if (!_isControlling.TryGetValue(other.IsControllingPath, out var isOtherControlling))
        {
            _isControlling[other.IsControllingPath] = isOtherControlling = await ReadAsync(other.IsControllingPath, cancellationToken).ConfigureAwait(false);
        }

        var isSteering = CreateUnknown();
        for (var index = 0; index < count; index++)
        {
            if (isControlling[index] is 1d)
            {
                values.IsSteeredByOther[index] = 0d;
            }
            else if (!double.IsNaN(isOtherControlling[index]) && values.IsSteeredByOther[index] is not 1d)
            {
                values.IsSteeredByOther[index] = isSteering[index] = isOtherControlling[index];
            }
        }

        var paths = new RecordedLoadControl(ModePath: null, other.RequestedPowerPath, other.ReasonPath, other.StatePath);
        await AddRequestsAsync(values, isSteering, paths, cancellationToken).ConfigureAwait(false);
    }

    // Only of the steps in which the manager steered, because the requests can change a moment later than the control ends. Otherwise a step would depend on
    // whether the read range contains a steered one.
    private async Task AddRequestsAsync(LoadControlValues values, double[] isSteering, RecordedLoadControl? paths, CancellationToken cancellationToken)
    {
        // Most managers only simulate.
        if (!isSteering.Contains(1d))
        {
            return;
        }

        var requestedPowers = await ReadAsync(paths?.RequestedPowerPath, cancellationToken).ConfigureAwait(false);
        var reasons = await ReadNamesAsync<LoadReasonKind>(paths?.ReasonPath, cancellationToken).ConfigureAwait(false);
        var states = await ReadNamesAsync<LoadControlState>(paths?.StatePath, cancellationToken).ConfigureAwait(false);
        for (var index = 0; index < count; index++)
        {
            if (isSteering[index] is 1d)
            {
                (values.RequestedPowers[index], values.Reasons[index]) = (requestedPowers[index], reasons[index]);
                values.HasUnknownRequest[index] = double.IsNaN(requestedPowers[index]) && !RunsByItself(states[index]);
            }
        }
    }

    // Also while the manager is active, for example because a meter is missing. Not while the device is given back or has refused its commands, because it
    // can still hold the last limit then.
    private static bool RunsByItself(double state) =>
        !double.IsNaN(state)
        && (LoadControlState)state is LoadControlState.NotControlled or LoadControlState.LeftToOwner;

    private Task<double[]> ReadAsync(string? path, CancellationToken cancellationToken) =>
        path is null ? Task.FromResult(CreateUnknown()) : series.ReadLastAsync(path, cancellationToken);

    private Task<double[]> ReadNamesAsync<T>(string? path, CancellationToken cancellationToken)
        where T : struct, Enum =>
        path is null ? Task.FromResult(CreateUnknown()) : series.ReadLastNameAsync<T>(path, cancellationToken);

    private double[] CreateUnknown()
    {
        var values = new double[count];
        Array.Fill(values, double.NaN);
        return values;
    }
}
