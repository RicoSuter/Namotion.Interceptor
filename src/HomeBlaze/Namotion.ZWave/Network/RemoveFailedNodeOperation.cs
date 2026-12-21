using Namotion.ZWave.SerialApi;

namespace Namotion.ZWave.Network;

/// <summary>
/// Removes a node that the controller has on its failed list: a ping, the check of that list, and the removal, which has no
/// STOP and is the request in flight until its callback. Nothing changes before the removal is written.
/// </summary>
internal sealed class RemoveFailedNodeOperation : ZWaveNetworkOperation
{
    // The statuses of the callback: 0 says that the node answered, 1 that it was removed and 2 that it could not be.
    private const byte NodeAnswered = 0;
    private const byte NodeRemoved = 1;
    private const byte NodeNotRemoved = 2;

    // What the flags of a response other than 0 say.
    private static readonly (byte Flag, string Reason)[] RefusalReasons =
    [
        (0x02, "the stick is not the primary controller"),
        (0x04, "it got no callback ID"),
        (0x08, "it did not find the device on its failed list"),
        (0x10, "it is busy"),
        (0x20, "it could not start the removal, maybe because the device answered")
    ];

    private readonly byte _nodeId;
    private readonly TaskCompletionSource _startCanceled = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public RemoveFailedNodeOperation(NetworkManagement management, byte nodeId)
        : base(management, ZWaveNetworkOperationKind.RemoveFailedNode, nodeId)
    {
        ArgumentOutOfRangeException.ThrowIfZero(nodeId);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(nodeId, NetworkManagementFrames.MaximumNodeId);
        _nodeId = nodeId;
    }

    /// <inheritdoc />
    private protected override void OnStartCanceled() => _startCanceled.TrySetResult();

    /// <inheritdoc />
    private protected override async Task PrepareAsync(CancellationToken cancellationToken)
    {
        if (_nodeId == Network.OwnNodeId || !Network.Nodes.TryGetValue(_nodeId, out var node))
        {
            throw new InvalidOperationException($"Node {_nodeId} is the Z-Wave controller or not in the network.");
        }

        // Also checks that the node's ID is in use.
        await base.PrepareAsync(cancellationToken).ConfigureAwait(false);

        // Beside the queue, so that it also reaches a node that is asleep. With route search, so that a node that answers
        // only through repeaters is not taken for a failed one.
        if (await node.SendQueue.PingAsync(CommandEncoding.DefaultTransmitOptions, cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException($"Node {_nodeId} answered, so it is not removed as a failed node.");
        }

        var response = await Network.Driver.SendRequestAsync(FunctionId.IsFailedNode, new[] { _nodeId }, cancellationToken).ConfigureAwait(false);
        switch (response.Payload)
        {
            case []:
                throw new ZWaveException("The Z-Wave controller sent an invalid response to IsFailedNode.");
            case [0, ..]:
                throw new InvalidOperationException($"The Z-Wave controller does not have node {_nodeId} on its failed list, so it cannot be removed as a failed node.");
        }
    }

    /// <inheritdoc />
    private protected override async Task<ZWaveNetworkOperationResult> ExecuteAsync()
    {
        var removal = SendAsync();
        await Task.WhenAny(removal, StartClaim.Accepted, _startCanceled.Task).WaitAsync(Aborted).ConfigureAwait(false);
        if (_startCanceled.Task.IsCompleted && StartClaim.TryCancel())
        {
            RefuseStart(new OperationCanceledException("The start was canceled."));
            return CreateResult(ZWaveNetworkOperationOutcome.NotRemoved, isStopConfirmed: true);
        }

        // Once it may have been written, only its response says whether it started, also after a cancellation.
        await Task.WhenAny(removal, StartClaim.Accepted).WaitAsync(Aborted).ConfigureAwait(false);
        if (StartClaim.Accepted.IsCompleted)
        {
            EndStart(await StartClaim.Accepted.ConfigureAwait(false));
        }
        else if (await removal.ConfigureAwait(false) is { } refusal)
        {
            RefuseStart(new ZWaveControllerException($"The Z-Wave controller did not start to remove node {_nodeId}: {DescribeRefusal(refusal.Payload)}."));
            return CreateResult(ZWaveNetworkOperationOutcome.NotRemoved, isStopConfirmed: true);
        }
        else
        {
            FailStart("The removal may have started, but it was not confirmed.", Network.CreateStoppedException());
        }

        SetStatus(Status with { Step = ZWaveNetworkOperationStep.Finishing });
        var outcome = await DecideAsync(await removal.WaitAsync(Aborted).ConfigureAwait(false)).ConfigureAwait(false);
        return CreateResult(outcome, isStopConfirmed: true);
    }

    private static string DescribeRefusal(byte[] payload)
    {
        var flags = payload.Length > 0 ? payload[0] : (byte)0;
        var reasons = string.Join(", ", RefusalReasons.Where(reason => (flags & reason.Flag) != 0).Select(reason => reason.Reason));
        return reasons.Length > 0 ? reasons : $"it answered with 0x{flags:X2}";
    }

    private void EndStart(bool isAccepted)
    {
        if (!isAccepted)
        {
            FailStart("The controller did not say whether it started the removal, so it may still remove the node.", new ZWaveTimeoutException("The Z-Wave controller did not answer RemoveFailedNode."));
        }
        else if (_startCanceled.Task.IsCompleted)
        {
            FailStart("The start was canceled, but the controller already removes the node.", new OperationCanceledException("The start was canceled."));
        }
        else
        {
            CompleteStart();
        }
    }

    // Without the callback, the outcome is unclear, whatever the node list says.
    private async Task<ZWaveNetworkOperationOutcome> DecideAsync(DataFrame? callback)
    {
        if (callback is not { Payload: [_, var status, ..] } || await TryReadNodeIdsAsync().ConfigureAwait(false) is not { } nodeIds)
        {
            return ZWaveNetworkOperationOutcome.Unclear;
        }

        return status switch
        {
            NodeRemoved when IsOnlyNodeRemoved(nodeIds) => ZWaveNetworkOperationOutcome.Removed,
            NodeAnswered or NodeNotRemoved when IsUnchanged(nodeIds) => ZWaveNetworkOperationOutcome.NotRemoved,
            _ => ZWaveNetworkOperationOutcome.Unclear
        };
    }

    // Returns the callback, the response that refused the removal, or null when neither came. Never faults.
    private async Task<DataFrame?> SendAsync()
    {
        var callbackId = NetworkOperationCallbackIds.Next();
        var callback = SerialApiCallback.FailedNodeRemoval(callbackId, NetworkOperationLimits.FailedNodeRemoval);
        try
        {
            return await Network.Driver.SendClaimedRequestAsync(FunctionId.RemoveFailedNode, new[] { _nodeId, callbackId }, callback, StartClaim).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // No callback came, the connection ended, or the start was canceled before it was written.
            return null;
        }
    }
}
