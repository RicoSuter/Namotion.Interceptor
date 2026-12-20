using HomeBlaze.History.Abstractions;
using HomeBlaze.Storage.Abstractions;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Virtual.Runtime;

/// <summary>Reads the last recorded number of a property, to continue from it after a restart.</summary>
internal static class HistoryRestore
{
    private static readonly HistoryRestoreResult NotRecording = new(null, "a history store that is not recording");

    /// <summary>
    /// Gets the newest number that the history stores recorded for the path. Not ready until every store can answer and
    /// one of them knows earlier runs, so that a value that is recorded is never taken for one that is not.
    /// </summary>
    public static async ValueTask<HistoryRestoreResult> TryGetLastNumberAsync(
        ISubjectRegistry registry, string propertyPath, CancellationToken cancellationToken)
    {
        // History stores are files of a storage, so more of them can appear until it has loaded.
        var subjects = registry.KnownSubjects.Keys.ToArray();
        if (subjects.OfType<IStorageContainer>().Any(storage => storage.Status != StorageStatus.Connected))
        {
            return new HistoryRestoreResult(null, "a storage that has not loaded");
        }

        // A store whose file is broken is missing here, and the store in memory alone knows nothing after a restart.
        var stores = subjects.OfType<IHistoryStore>().ToArray();
        if (!stores.Any(store => store.IsPersistent))
        {
            return new HistoryRestoreResult(null, "a history store that keeps its data after a restart");
        }

        // A store that is not running has no coverage. Checked before and after the lookups, so that neither one that
        // starts nor one that stops during them is taken for one that has recorded nothing.
        if (HasStoppedStore(stores))
        {
            return NotRecording;
        }

        HistoryPoint? newest = null;
        foreach (var store in stores)
        {
            var sample = await store.GetLastRecordedNumberAsync(propertyPath, cancellationToken).ConfigureAwait(false);
            if (sample is not null && (newest is null || sample.Timestamp > newest.Timestamp))
            {
                newest = sample;
            }
        }

        return HasStoppedStore(stores) ? NotRecording : new HistoryRestoreResult(newest?.Number, null);
    }

    private static bool HasStoppedStore(IHistoryStore[] stores) => stores.Any(store => store.CoverageRanges.IsEmpty);
}
