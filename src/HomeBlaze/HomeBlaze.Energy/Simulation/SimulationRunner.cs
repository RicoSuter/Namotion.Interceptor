using HomeBlaze.Energy.Simulation.Recording;
using HomeBlaze.Energy.Simulation.Recording.RealManager;
using HomeBlaze.Energy.Simulation.Setup;
using HomeBlaze.History.Abstractions;

namespace HomeBlaze.Energy.Simulation;

/// <summary>
/// Reads the history and simulates it until now, in pieces of about a day. It keeps its state, so that the next update only adds the new time.
/// </summary>
/// <remarks>One update at a time, it is not thread-safe.</remarks>
/// <param name="getStores">Gets the history stores.</param>
internal sealed class SimulationRunner(Func<IEnumerable<IHistoryStore>> getStores)
{
    private static readonly TimeSpan Step = TimeSpan.FromSeconds(30);

    // With the steps around it that a piece also needs, it stays within one query of a day per value.
    private static readonly TimeSpan PieceLength = TimeSpan.FromHours(23);

    private readonly RecordedModes _modes = new(getStores);
    private OngoingSimulation? _simulation;

    /// <summary>
    /// Whether the last setup has results.
    /// </summary>
    public bool HasResults => _simulation is { } simulation && simulation.Until > simulation.Start;

    /// <summary>
    /// Simulates until now. It starts again when the setup is another one, or when a store has got values for the already simulated time. The
    /// time before the first store has recorded anything is left out.
    /// </summary>
    /// <param name="setup">The setup of the simulation.</param>
    /// <param name="now">The current time.</param>
    /// <param name="reportProgress">Gets the share from 0 to 1 of the time that is simulated, after every piece.</param>
    /// <param name="isOutdated">Whether the setup is no longer the right one, so that the update should end.</param>
    /// <param name="cancellationToken">Cancels the update.</param>
    /// <returns>The results until now, or null when there is nothing new or the update ended early.</returns>
    public async Task<SimulationUpdate?> UpdateAsync(
        SimulationSetup setup, DateTimeOffset now, Action<decimal> reportProgress, Func<bool> isOutdated, CancellationToken cancellationToken)
    {
        setup = await _modes.ApplyAsync(setup, now, cancellationToken).ConfigureAwait(false);
        if (_simulation?.Setup.IsSameAs(setup) == false)
        {
            Reset();
        }

        var recorded = new RecordedTime(getStores(), now, Step);
        if (recorded.IsEmpty)
        {
            return null;
        }

        if (_simulation is not { } simulation || recorded.GetCoveredTime(setup.Start, simulation.Until) > simulation.CoveredTime)
        {
            var recordingStart = BucketAlignment.BucketStart(recorded.Start, Step);
            _simulation = simulation = new OngoingSimulation(setup, recordingStart > setup.Start ? recordingStart : setup.Start, getStores);
        }

        SimulationUpdate? update = null;
        var end = BucketAlignment.BucketStart(recorded.End - setup.LongestReportingDelay, Step);
        while (simulation.Until < end)
        {
            if (isOutdated())
            {
                return null;
            }

            update = await simulation.ContinueAsync(end, cancellationToken).ConfigureAwait(false);
            reportProgress((decimal)(simulation.Until - simulation.Start).Ticks / (end - simulation.Start).Ticks);

            // So that a long simulation does not keep a thread from other work.
            await Task.Yield();
        }

        return update;
    }

    /// <summary>
    /// Forgets everything, so that the next update starts again.
    /// </summary>
    public void Reset() => _simulation = null;

    /// <summary>
    /// Gets the paths of the recorded properties that miss values, with the share from 0 to 1 of the simulated time.
    /// </summary>
    public IEnumerable<(string Path, decimal Share)> GetMissingShares() => _simulation?.GetMissingShares() ?? [];

    private sealed class OngoingSimulation(SimulationSetup setup, DateTimeOffset start, Func<IEnumerable<IHistoryStore>> getStores)
    {
        private readonly TimelineReader _reader = new(getStores);
        private readonly SimulationEngine _engine = new(setup.Options);
        private readonly Dictionary<string, int> _missingSteps = new(StringComparer.Ordinal);
        private SimulationState? _state;

        public SimulationSetup Setup { get; } = setup;

        /// <summary>The start of the simulated time.</summary>
        public DateTimeOffset Start { get; } = start;

        /// <summary>The end of the simulated time.</summary>
        public DateTimeOffset Until { get; private set; } = start;

        /// <summary>How much of the simulated time was recorded when it was simulated.</summary>
        public TimeSpan CoveredTime { get; private set; }

        public IEnumerable<(string Path, decimal Share)> GetMissingShares() =>
            _missingSteps.Select(entry => (entry.Key, entry.Value / (decimal)((Until - Start) / Step)));

        public async Task<SimulationUpdate> ContinueAsync(DateTimeOffset end, CancellationToken cancellationToken)
        {
            var state = _state ??= _engine.Start(Start);

            // While a car stays plugged in, every piece starts again at its plug in. Doubling the time keeps the effort in proportion to it.
            var repeated = Until - state.Time;
            var pieceEnd = Until + (repeated > PieceLength ? repeated : PieceLength);
            var to = pieceEnd < end ? pieceEnd : end;

            var timeline = await _reader.ReadAsync(Setup.Sources, state.Time, to, Step, cancellationToken).ConfigureAwait(false);
            var update = _engine.Run(state, timeline, cancellationToken);

            // What the values were read with, because a store can be down for a part of the read only.
            CoveredTime += _reader.GetRecordedTime(Until, to);
            foreach (var (path, count) in timeline.MissingValues.Count((int)(repeated / Step)))
            {
                _missingSteps[path] = _missingSteps.GetValueOrDefault(path) + count;
            }

            (_state, Until) = (update.Checkpoint, to);
            return update;
        }
    }
}
