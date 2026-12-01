using Microsoft.Extensions.Logging;
using Namotion.ZWave.SerialApi;

namespace Namotion.ZWave.Network;

/// <summary>
/// Adds a node: the device is found, the controller assigns its node ID and reports PROTOCOL_DONE, and only its DONE to a
/// STOP with that node ID says that it finished.
/// </summary>
internal sealed class AddNodeOperation(NetworkManagement management, TimeSpan window, Func<byte, Task>? onNodeIdAssigned)
    : WindowOperation(management, ZWaveNetworkOperationKind.AddNode, FunctionId.AddNodeToNetwork, window, NetworkOperationLimits.AssignedId)
{
    // Whether the caller handled the assigned ID; never faults.
    private Task<bool> _assignment = Task.FromResult(true);

    /// <inheritdoc />
    protected override async Task<bool> FollowDeviceAsync(OperationCallback report, OperationDeadline deadline)
    {
        if (!NetworkManagementFrames.TryParseAssignedNodeId(report.Payload, out var nodeId))
        {
            return false;
        }

        var isController = report.Status == NetworkManagementStatus.Controller;
        SetStatus(Status with { Step = ZWaveNetworkOperationStep.Finishing, NodeId = nodeId, IsController = isController });
        if (!IsInUse(nodeId))
        {
            // Saves the cache without an old entry under this ID, which must not be restored for the new device later.
            Management.Notify(() => Network.RequestNodeCacheSave(isImmediate: true));

            // Outside the dispatch loop and this one, so that it holds up no callback; the controller doesn't wait for it.
            _assignment = Task.Run(() => AssignAsync(nodeId), CancellationToken.None);
        }

        var limit = NetworkOperationLimits.GetProtocolDone(Network.Nodes.Values.Select(node => node.ProtocolInfo), Network.KnownNodeIds.Count(), isController);
        return await ReadCallbackAsync(StartDeadline(limit)).ConfigureAwait(false) is { Status: NetworkManagementStatus.ProtocolDone }
            && await StopAndWaitAsync(followsDevice: false).ConfigureAwait(false) is { Status: NetworkManagementStatus.Done, Payload: var done }
            && NetworkManagementFrames.GetNodeId(done) == nodeId;
    }

    /// <inheritdoc />
    protected override async Task<ZWaveNetworkOperationOutcome> DecideAsync(IReadOnlySet<byte> nodeIds)
    {
        var nodeId = NodeId.GetValueOrDefault();
        if (IsInUse(nodeId))
        {
            return nodeId != Network.OwnNodeId && IsUnchanged(nodeIds)
                ? ZWaveNetworkOperationOutcome.AlreadyInNetwork
                : ZWaveNetworkOperationOutcome.Unclear;
        }

        return nodeIds.SetEquals(Network.KnownNodeIds.Append(nodeId)) && await NodePublisher.TryPublishAsync(Network, nodeId, _assignment, Aborted).ConfigureAwait(false)
            ? ZWaveNetworkOperationOutcome.Added
            : ZWaveNetworkOperationOutcome.Unclear;
    }

    private bool IsInUse(byte nodeId) => nodeId == Network.OwnNodeId || Network.KnownNodeIds.Contains(nodeId);

    private async Task<bool> AssignAsync(byte nodeId)
    {
        try
        {
            await (onNodeIdAssigned?.Invoke(nodeId) ?? Task.CompletedTask).ConfigureAwait(false);
            return true;
        }
        catch (Exception exception)
        {
            Network.Logger.TryLog(LogLevel.Warning, exception, "The caller could not handle the assigned node ID {NodeId}, so its node is not set up in this connection.", nodeId);
            return false;
        }
    }
}
