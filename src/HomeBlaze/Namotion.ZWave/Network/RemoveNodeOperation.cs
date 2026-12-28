using Namotion.ZWave.SerialApi;

namespace Namotion.ZWave.Network;

/// <summary>Removes a node: the device is found, the controller reports its node ID, resets it and reports DONE.</summary>
internal sealed class RemoveNodeOperation(NetworkManagement management, TimeSpan window)
    : WindowOperation(management, ZWaveNetworkOperationKind.RemoveNode, FunctionId.RemoveNodeFromNetwork, window, NetworkOperationLimits.Removal)
{
    /// <inheritdoc />
    protected override async Task<bool> FollowDeviceAsync(OperationCallback report, OperationDeadline deadline)
    {
        // The ID is reliable only here. Any other ID, such as 0, is not a node of this network.
        var nodeId = NetworkManagementFrames.GetNodeId(report.Payload);
        SetStatus(Status with { Step = ZWaveNetworkOperationStep.Finishing, NodeId = Network.KnownNodeIds.Contains(nodeId) ? nodeId : null });

        // The limit also covers the wait for the report.
        return await ReadCallbackAsync(deadline).ConfigureAwait(false) is { Status: NetworkManagementStatus.Done };
    }

    /// <inheritdoc />
    protected override Task<ZWaveNetworkOperationOutcome> DecideAsync(IReadOnlySet<byte> nodeIds)
    {
        if (IsUnchanged(nodeIds))
        {
            return Task.FromResult(ZWaveNetworkOperationOutcome.ForeignDeviceReset);
        }

        return Task.FromResult(IsOnlyNodeRemoved(nodeIds) ? ZWaveNetworkOperationOutcome.Removed : ZWaveNetworkOperationOutcome.Unclear);
    }
}
