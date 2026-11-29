namespace Namotion.ZWave.NodeCache;

/// <summary>
/// Stores the static facts of a network between connections, so that a known node needs no interview.
/// </summary>
public interface IZWaveNodeCache
{
    /// <summary>
    /// Loads the snapshot of a network, or null when none is stored or it has another format version.
    /// </summary>
    /// <exception cref="InvalidDataException">The stored snapshot is broken; the controller then ignores the cache.</exception>
    ValueTask<ZWaveNetworkSnapshot?> LoadAsync(uint homeId, CancellationToken cancellationToken);

    /// <summary>Replaces the stored snapshot of a network. Calls never overlap.</summary>
    ValueTask SaveAsync(uint homeId, ZWaveNetworkSnapshot snapshot, CancellationToken cancellationToken);
}
