namespace Namotion.ZWave.NodeCache;

/// <summary>
/// Stores the static facts of a network between connections, so that a known node needs no interview.
/// </summary>
public interface IZWaveNodeCache
{
    /// <summary>
    /// Loads the snapshot of a network, or null when none is stored or it has another format version. Any exception other
    /// than <see cref="InvalidDataException"/>, such as an <see cref="IOException"/> of a file that is locked for a moment,
    /// counts as transient: the controller ignores the cache and saves nothing in that connection.
    /// </summary>
    /// <exception cref="InvalidDataException">The stored snapshot is broken; the controller then ignores the cache and its next save replaces it.</exception>
    ValueTask<ZWaveNetworkSnapshot?> LoadAsync(uint homeId, CancellationToken cancellationToken);

    /// <summary>Replaces the stored snapshot of a network. Calls never overlap.</summary>
    ValueTask SaveAsync(uint homeId, ZWaveNetworkSnapshot snapshot, CancellationToken cancellationToken);
}
