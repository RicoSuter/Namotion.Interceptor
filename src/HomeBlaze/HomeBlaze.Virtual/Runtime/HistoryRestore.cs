using HomeBlaze.History.Abstractions;
using HomeBlaze.Storage.Abstractions;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Virtual.Runtime;

/// <summary>Reads the last recorded number of a property, to continue from it after a restart.</summary>
internal static class HistoryRestore
{
    /// <summary>
    /// Gets the newest number that the history stores recorded for the path before <paramref name="now"/>. Not ready
    /// until every store can answer, so that a value that is recorded is never taken for one that is not.
    /// </summary>
    public static async ValueTask<HistoryRestoreResult> TryGetLastNumberAsync(
        ISubjectRegistry registry, string propertyPath, DateTimeOffset now, CancellationToken cancellationToken)
    {
        // History stores are files of a storage. One that has loaded, such as the store in memory, knows nothing after a
        // restart, so the answer has to wait until no other store can appear.
        var subjects = registry.KnownSubjects.Keys.ToArray();
        if (subjects.OfType<IStorageContainer>().Any(storage => storage.Status != StorageStatus.Connected))
        {
            return new HistoryRestoreResult(null, "a storage that has not loaded");
        }

        var stores = subjects.OfType<IHistoryStore>().ToArray();
        if (stores.Length == 0)
        {
            return new HistoryRestoreResult(null, "a history store");
        }

        HistoryPoint? newest = null;
        foreach (var store in stores)
        {
            var sample = await store.GetLastNumericSampleBeforeAsync(propertyPath, now, cancellationToken).ConfigureAwait(false);
            if (sample is not null && (newest is null || sample.Timestamp > newest.Timestamp))
            {
                newest = sample;
            }
        }

        // A store that is stopped answers like one that has recorded nothing, but has no coverage. Checked after the
        // lookups, so that one that stopped during them counts as well.
        return stores.Any(store => store.CoverageRanges.IsEmpty)
            ? new HistoryRestoreResult(null, "a history store that is not recording")
            : new HistoryRestoreResult(newest?.Number, null);
    }
}
