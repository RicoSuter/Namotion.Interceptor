using System.Collections.Frozen;
using Microsoft.Extensions.Logging;
using Namotion.ZWave.SerialApi;

namespace Namotion.ZWave.Network;

/// <summary>Publishes an added node in the running connection.</summary>
internal static class NodePublisher
{
    private const int ProtocolInfoAttempts = 3;

    /// <summary>
    /// Waits for the <paramref name="assignment"/>, which is the caller's work on the assigned ID and returns whether it
    /// succeeded, reads the protocol info of the node and publishes it, then requests its route and neighbors when link
    /// diagnostics are read. Returns false, with a Warning, when one of them fails: the node then appears only in the next
    /// connection.
    /// </summary>
    public static async Task<bool> TryPublishAsync(ZWaveNetwork network, byte nodeId, Task<bool> assignment, CancellationToken aborted)
    {
        if (!await WaitForAssignmentAsync(network, nodeId, assignment, aborted).ConfigureAwait(false)
            || await TryReadProtocolInfoAsync(network, nodeId, aborted).ConfigureAwait(false) is not { } protocolInfo)
        {
            return false;
        }

        var isPublished = false;
        await network.InvokeAsync(() => isPublished = TryPublish(network, nodeId, protocolInfo)).ConfigureAwait(false);
        return isPublished;
    }

    // On the dispatch loop, in one work item: an event of the node can't come before NodeAdded, and the interview keeps the
    // node awake before its queue starts, which could otherwise send it to sleep.
    private static bool TryPublish(ZWaveNetwork network, byte nodeId, ZWaveProtocolInfo protocolInfo)
    {
        // Never the case, as the ID was not in use, but an ID must always mean the same node in a connection.
        if (network.Nodes.ContainsKey(nodeId))
        {
            return false;
        }

        // The protocol exchange just worked, so a node that can sleep is awake. Otherwise its interview finds that out.
        var node = new ZWaveNode(network, nodeId, protocolInfo, protocolInfo.CanSleep ? ZWaveNodeStatus.Awake : ZWaveNodeStatus.Alive)
        {
            IsAdded = true
        };
        network.SetNodes(network.Nodes.Append(KeyValuePair.Create(nodeId, node)).ToFrozenDictionary());
        network.Logger.TryLog(LogLevel.Information, null, "Node {NodeId} was added.", nodeId);
        network.Management.InterviewGate.BeginPriority(node);
        network.Controller.OnNodeAdded(new ZWaveNodeAddedEventArgs(node));
        node.SendQueue.Start();
        network.Controller.LinkDiagnostics?.RequestAll(node);
        return true;
    }

    private static async Task<bool> WaitForAssignmentAsync(ZWaveNetwork network, byte nodeId, Task<bool> assignment, CancellationToken aborted)
    {
        try
        {
            return await assignment.WaitAsync(NetworkOperationLimits.NodeIdAssignedCallback, network.Options.TimeProvider, aborted).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            network.Logger.TryLog(
                LogLevel.Warning,
                null,
                "The caller did not handle the assigned node ID {NodeId} within {Timeout} s, so its node is not set up in this connection.",
                nodeId, NetworkOperationLimits.NodeIdAssignedCallback.TotalSeconds);
            return false;
        }
    }

    private static async Task<ZWaveProtocolInfo?> TryReadProtocolInfoAsync(ZWaveNetwork network, byte nodeId, CancellationToken aborted)
    {
        for (var attempt = 1; attempt <= ProtocolInfoAttempts; attempt++)
        {
            try
            {
                if (await ProtocolInfoReader.ReadAsync(network.Driver, nodeId, aborted).ConfigureAwait(false) is { } protocolInfo)
                {
                    return protocolInfo;
                }
            }
            catch (ZWaveException exception) when (exception is not ZWaveConnectionException)
            {
                network.Logger.TryLog(LogLevel.Debug, exception, "Attempt {Attempt} to read the protocol info of node {NodeId} failed.", attempt, nodeId);
            }
        }

        network.Logger.TryLog(LogLevel.Warning, null, "The protocol info of node {NodeId} could not be read, so it is not set up in this connection.", nodeId);
        return null;
    }
}
