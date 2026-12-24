using HomeBlaze.History.Abstractions;

namespace HomeBlaze.Energy.Simulation.Setup;

/// <summary>
/// Lets history know the modes of the loads, whether the manager is active and what it does with each load. History only records changes, so a value that is the same since the
/// start is not known. These values therefore begin as null and get their value when history records.
/// </summary>
/// <param name="manager">The manager.</param>
internal sealed class RecordedControl(EnergyManager manager)
{
    // A store that is broken or still opens its files must not hold back the others for ever.
    private static readonly TimeSpan MaximumWait = TimeSpan.FromMinutes(5);

    private DateTimeOffset? _startedAt;
    private bool _isRecording;

    /// <summary>
    /// Shows the present values to the history if it records.
    /// </summary>
    /// <param name="stores">The history stores.</param>
    /// <param name="now">The current time.</param>
    public void Update(IEnumerable<IHistoryStore> stores, DateTimeOffset now)
    {
        _startedAt ??= now;
        _isRecording = _isRecording || IsRecording([.. stores.Where(store => store.IsRecording)], _startedAt.Value, now);
        if (!_isRecording)
        {
            return;
        }

        // Every time, because a saved configuration has replaced the loads, and the control can have changed at the same moment.
        Record(manager);
        foreach (var load in manager.Loads.Values)
        {
            load?.RecordMode();
            load?.RecordControl();
        }
    }

    /// <summary>
    /// Shows the history whether the manager controls the loads now.
    /// </summary>
    public static void Record(EnergyManager manager)
    {
        bool isControlling;
        do
        {
            isControlling = IsControlling(manager);
            manager.IsControlling = isControlling;
        }

        // The control can have changed on its own thread meanwhile, and then this value would be the last one.
        while (isControlling != IsControlling(manager));
    }

    private static bool IsControlling(EnergyManager manager) => manager.Control is ControlState.Active or ControlState.DataMissing;

    // What a store has recorded before the start, it has recorded before a restart.
    private static bool IsRecording(IHistoryStore[] stores, DateTimeOffset startedAt, DateTimeOffset now)
    {
        var recordingCount = stores.Count(store => store.CoverageRanges is [.., var last] && last.To >= startedAt);
        return recordingCount > 0 && (recordingCount == stores.Length || now - startedAt >= MaximumWait);
    }
}
