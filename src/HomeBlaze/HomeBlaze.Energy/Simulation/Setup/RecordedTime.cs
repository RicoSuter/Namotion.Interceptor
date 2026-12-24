using System.Collections.Immutable;
using HomeBlaze.Energy.Simulation.Recording;
using HomeBlaze.Energy.Simulation.Recording.Steps;
using HomeBlaze.History.Abstractions;

namespace HomeBlaze.Energy.Simulation.Setup;

/// <summary>
/// The time that the history stores have recorded at one moment.
/// </summary>
internal sealed class RecordedTime
{
    // A store that has not recorded for this long does not record anymore, so the others do not wait for it.
    private static readonly TimeSpan MaximumPause = TimeSpan.FromMinutes(15);

    // A change reaches the stores a moment after it happened.
    private static readonly TimeSpan RecordingDelay = TimeSpan.FromSeconds(30);

    private readonly ImmutableArray<HistoryCoverage> _ranges;
    private readonly ImmutableArray<HistoryCoverage> _wholeSteps;

    /// <param name="stores">The history stores.</param>
    /// <param name="now">The current time.</param>
    /// <param name="step">The length of the steps that the history is read in.</param>
    public RecordedTime(IEnumerable<IHistoryStore> stores, DateTimeOffset now, TimeSpan step)
    {
        var recorded = stores
            .Select(store => (Store: store, Ranges: store.CoverageRanges))
            .Where(entry => !entry.Ranges.IsEmpty)
            .ToArray();
        _ranges = HistoryCoverage.Normalize(recorded.SelectMany(entry => entry.Ranges));
        _wholeSteps = HistoryCoverage.Normalize(recorded
            .Where(entry => entry.Store.SupportedAggregations.Contains(HistoryAggregations.TimeWeightedAverage))
            .SelectMany(entry => WholeSteps.Within(entry.Ranges, step)));

        // A store that writes its values in batches claims the last minutes later than one in memory. What is simulated before all of them have
        // recorded it would stay a gap.
        var currentEnds = recorded
            .Where(entry => entry.Store.IsRecording)
            .Select(entry => entry.Ranges[^1].To)
            .Where(end => end >= now - MaximumPause)
            .ToArray();
        var end = currentEnds.Length > 0 ? currentEnds.Min() : recorded.Select(entry => entry.Ranges[^1].To).DefaultIfEmpty(now).Max();
        End = end < now - RecordingDelay ? end : now - RecordingDelay;
    }

    /// <summary>
    /// Whether nothing is recorded, also while the stores are still starting.
    /// </summary>
    public bool IsEmpty => _ranges.IsEmpty;

    /// <summary>
    /// When the first store has started to record. Only valid when something is recorded.
    /// </summary>
    public DateTimeOffset Start => _ranges[0].From;

    /// <summary>
    /// Until when the stores have recorded everything.
    /// </summary>
    public DateTimeOffset End { get; }

    /// <summary>
    /// Gets how much of a time is recorded. Only steps count that one store has recorded completely and can average,
    /// because no other step is ever read completely.
    /// </summary>
    public TimeSpan GetCoveredTime(DateTimeOffset from, DateTimeOffset to) => from < to
        ? HistoryCoverage.CoveredDuration(_wholeSteps, new HistoryCoverage(from, to))
        : TimeSpan.Zero;
}
