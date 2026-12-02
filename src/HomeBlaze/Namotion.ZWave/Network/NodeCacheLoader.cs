using Microsoft.Extensions.Logging;
using Namotion.ZWave.DeviceDatabase;
using Namotion.ZWave.NodeCache;

namespace Namotion.ZWave.Network;

/// <summary>
/// Loads the node cache of a connection and restores the nodes it knows, before the interview starts.
/// </summary>
internal static class NodeCacheLoader
{
    /// <summary>
    /// Loads the snapshot of <see cref="ZWaveControllerOptions.NodeCache"/>, restores each node whose protocol info equals
    /// the controller's, looks up the device description of each restored node at the
    /// <see cref="ZWaveInterviewStage.DeviceDatabase"/> stage or later, and returns the writer of the connection, null
    /// without a cache, and whether the snapshot has an entry of a node that is not in the network. A cache that fails to load is ignored with a Warning: a broken one
    /// (<see cref="InvalidDataException"/>) is replaced by the next save, while after any other failure, such as a file that
    /// is locked for a moment, nothing is saved in this connection, so a good cache is not overwritten.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The network was disposed.</exception>
    /// <exception cref="ZWaveConnectionException">The connection failed.</exception>
    /// <exception cref="OperationCanceledException">The <paramref name="cancellationToken"/> was canceled.</exception>
    public static async Task<(NodeCacheWriter? Writer, bool HasRemovedNodes)> OpenAsync(ZWaveNetwork network, uint homeId, CancellationToken cancellationToken)
    {
        if (network.Options.NodeCache is not { } cache)
        {
            return (null, false);
        }

        var hasRemovedNodes = false;
        var (snapshot, canSave) = await TryLoadAsync(network.Logger, cache, homeId, cancellationToken).ConfigureAwait(false);
        if (snapshot is not null)
        {
            var restored = new List<ZWaveNode>();
            hasRemovedNodes = snapshot.Nodes.Any(node => node is not null && !network.Nodes.ContainsKey(node.NodeId));
            await network.InvokeAsync(() => Restore(network, snapshot, restored)).ConfigureAwait(false);
            await ApplyDeviceDescriptionsAsync(network, restored).ConfigureAwait(false);
        }

        return (canSave ? new NodeCacheWriter(network, cache, homeId) : null, hasRemovedNodes);
    }

    private static async Task<(ZWaveNetworkSnapshot? Snapshot, bool CanSave)> TryLoadAsync(ILogger logger, IZWaveNodeCache cache, uint homeId, CancellationToken cancellationToken)
    {
        try
        {
            // WaitAsync, so that a cache that ignores the token cannot hang the connect.
            var snapshot = await cache.LoadAsync(homeId, cancellationToken).AsTask().WaitAsync(cancellationToken).ConfigureAwait(false);
            if (snapshot is not null && (snapshot.FormatVersion != ZWaveNetworkSnapshot.CurrentFormatVersion || snapshot.Nodes.IsDefault))
            {
                logger.TryLog(LogLevel.Warning, null, "The Z-Wave node cache returned a snapshot of format version {FormatVersion} or without nodes; every node is interviewed.", snapshot.FormatVersion);
                return (null, true);
            }

            return (snapshot, true);
        }
        catch (InvalidDataException exception)
        {
            // The details go to Debug only, as the message of a file cache may name the file, which holds the home ID.
            logger.TryLog(LogLevel.Warning, null, "The Z-Wave node cache is broken; every node is interviewed and the cache is replaced. The details are logged at Debug.");
            logger.TryLog(LogLevel.Debug, exception, "Loading the Z-Wave node cache failed.");
            return (null, true);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.TryLog(LogLevel.Warning, null, "Loading the Z-Wave node cache failed with {ExceptionType}; every node is interviewed, and the cache is not saved in this connection, so that it is not overwritten. The details are logged at Debug.", exception.GetType().Name);
            logger.TryLog(LogLevel.Debug, exception, "Loading the Z-Wave node cache failed.");
            return (null, false);
        }
    }

    // On the dispatch loop. The controller's own node is not cached; a cached node that is not in the network is dropped.
    private static void Restore(ZWaveNetwork network, ZWaveNetworkSnapshot snapshot, List<ZWaveNode> restored)
    {
        var snapshots = new Dictionary<byte, ZWaveNodeSnapshot>(snapshot.Nodes.Length);
        foreach (var nodeSnapshot in snapshot.Nodes)
        {
            if (nodeSnapshot is not null)
            {
                snapshots.TryAdd(nodeSnapshot.NodeId, nodeSnapshot);
            }
        }

        foreach (var node in network.Nodes.Values)
        {
            if (node.Id != network.OwnNodeId
                && snapshots.TryGetValue(node.Id, out var nodeSnapshot)
                && NodeSnapshots.TryRestore(network, node, nodeSnapshot))
            {
                restored.Add(node);
            }
        }
    }

    // Off the dispatch loop, as the first lookup loads the embedded index; only the results are applied there.
    private static async Task ApplyDeviceDescriptionsAsync(ZWaveNetwork network, List<ZWaveNode> restored)
    {
        var descriptions = new List<(ZWaveNode Node, ZWaveDeviceDescription? Description)>();
        foreach (var node in restored.Where(node => node.InterviewStage >= ZWaveInterviewStage.DeviceDatabase))
        {
            descriptions.Add((node, DeviceDescriptionLookup.Find(node, network.Logger)));
        }

        if (descriptions.Count > 0)
        {
            await network.InvokeAsync(() =>
            {
                foreach (var (node, description) in descriptions)
                {
                    node.State = node.State with { DeviceDescription = description };
                }
            }).ConfigureAwait(false);
        }
    }
}
