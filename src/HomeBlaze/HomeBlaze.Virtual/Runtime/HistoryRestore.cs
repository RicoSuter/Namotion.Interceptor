using HomeBlaze.History.Abstractions;
using HomeBlaze.Storage.Abstractions;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Virtual.Runtime;

/// <summary>Reads the last recorded number of a property, to continue from it after a restart.</summary>
internal static class HistoryRestore
{
    /// <summary>
    /// Gets the newest number that the history stores recorded for the path. Not ready until every storage has loaded and
    /// one store knows earlier runs. Throws when a store cannot answer, so that a value that is recorded is never taken
    /// for one that is not.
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

        HistoryPoint? newest = null;
        foreach (var store in stores)
        {
            var sample = await store.GetLastRecordedNumberAsync(propertyPath, cancellationToken).ConfigureAwait(false);
            if (sample is not null && (newest is null || sample.Timestamp > newest.Timestamp))
            {
                newest = sample;
            }
        }

        return new HistoryRestoreResult(newest?.Number, null);
    }
}
