using Microsoft.Extensions.Logging;
using Namotion.ZWave.SerialApi;

namespace Namotion.ZWave.Network;

/// <summary>How a run of a node's interview ended.</summary>
internal enum InterviewResult
{
    Complete,

    /// <summary>An attempt failed while the node was dead; its interview starts again with fresh attempts once it is alive.</summary>
    Dead,

    /// <summary>
    /// Every attempt failed, or the interview failed unexpectedly; the next connection or a reinterview interviews the node
    /// again.
    /// </summary>
    GaveUp
}

/// <summary>
/// The interview of one node: attempts that each resume after the last completed stage. Every result is applied on the
/// dispatch loop.
/// </summary>
internal sealed class NodeInterview(ZWaveNetwork network, ZWaveController controller, ZWaveNode node)
{
    private const int NodeInfoQueries = 2;
    private static readonly TimeSpan MaximumRetryDelay = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan RetryDelayStep = TimeSpan.FromSeconds(5);

    private readonly ILogger _logger = network.Logger;

    // The capability interview of this run asked for the supported reports, so its refresh does not ask the node again
    // for one it did not answer.
    private bool _hasInterviewedCapabilities;

    /// <summary>
    /// Runs attempts until the interview is complete, an attempt failed while the node was dead or <see cref="ZWaveControllerOptions.InterviewAttempts"/>
    /// attempts failed. Each attempt and the reading of the current values waits for the <see cref="InterviewGate"/>, which
    /// costs no attempt.
    /// </summary>
    /// <param name="previousKeepAwake">
    /// Keeps the node awake until the first attempt does that itself, also while the gate is closed, or null.
    /// </param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="OperationCanceledException">The <paramref name="cancellationToken"/> was canceled.</exception>
    /// <exception cref="ObjectDisposedException">The network was disposed.</exception>
    /// <exception cref="ZWaveConnectionException">The connection failed.</exception>
    public async Task<InterviewResult> RunAsync(NodeKeepAwake? previousKeepAwake, CancellationToken cancellationToken)
    {
        var attempts = network.Options.InterviewAttempts;
        var attempt = 0;
        while (true)
        {
            // While it waits, only the previous handle keeps the node awake.
            await network.Management.InterviewGate.WaitAsync(node, cancellationToken).ConfigureAwait(false);
            attempt++;
            var before = node.State;
            try
            {
                // Held for the whole attempt, so that a sleeping node is not sent to sleep between its steps; released
                // before the retry delay, which is longer than a node stays awake.
                var keepAwake = await NodeKeepAwake.AcquireAsync(network, node).ConfigureAwait(false);
                await using (keepAwake.ConfigureAwait(false))
                {
                    // Only now, so that the node is not sent to sleep in between; later attempts find it released.
                    await (previousKeepAwake?.DisposeAsync() ?? ValueTask.CompletedTask).ConfigureAwait(false);
                    if (await RunAttemptAsync(attempt >= attempts, cancellationToken).ConfigureAwait(false))
                    {
                        return InterviewResult.Complete;
                    }
                }

                // Only the current values are left, which wait for the gate, so the attempt did not fail.
                attempt--;
                continue;
            }
            catch (Exception exception) when (IsAttemptFailure(exception) && !cancellationToken.IsCancellationRequested)
            {
                if (WasDeadSince(before))
                {
                    _logger.TryLog(LogLevel.Warning, exception, "The interview of node {NodeId} stopped until the node is alive again: the node was dead.", node.Id);
                    return InterviewResult.Dead;
                }

                if (attempt >= attempts)
                {
                    _logger.TryLog(LogLevel.Warning, exception, "The interview of node {NodeId} failed {Attempts} times; it is given up until the next connection.", node.Id, attempt);
                    return InterviewResult.GaveUp;
                }

                _logger.TryLog(LogLevel.Warning, exception, "Interview attempt {Attempt} of {Attempts} of node {NodeId} failed.", attempt, attempts, node.Id);
            }

            var delay = TimeSpan.FromTicks(Math.Min(MaximumRetryDelay.Ticks, attempt * RetryDelayStep.Ticks));
            await Task.Delay(delay, network.Options.TimeProvider, cancellationToken).ConfigureAwait(false);
        }
    }

    // Each stage is skipped once it is complete, so a later attempt resumes after the last completed one. A failure throws.
    // The current values are read last, still while the node is kept awake, and their failure does not fail the attempt
    // unless the node was dead. Returns false when they are still to be read, as the gate closed during the attempt.
    private async Task<bool> RunAttemptAsync(bool isLastAttempt, CancellationToken cancellationToken)
    {
        if (node.InterviewStage < ZWaveInterviewStage.NodeInfo)
        {
            await PingUnlessAliveAsync(cancellationToken).ConfigureAwait(false);
            await QueryNodeInformationAsync(cancellationToken).ConfigureAwait(false);
            await SetStageAsync(ZWaveInterviewStage.NodeInfo).ConfigureAwait(false);
        }

        if (node.InterviewStage < ZWaveInterviewStage.CommandClasses)
        {
            _hasInterviewedCapabilities = true;
            await new CommandClassInterview(network, node, isLastAttempt).RunAsync(cancellationToken).ConfigureAwait(false);
            await new CapabilityInterview(network, node).RunAsync(cancellationToken).ConfigureAwait(false);
            await SetStageAsync(ZWaveInterviewStage.CommandClasses).ConfigureAwait(false);
        }

        if (node.InterviewStage < ZWaveInterviewStage.DeviceDatabase)
        {
            var description = DeviceDescriptionLookup.Find(node, _logger);
            await network.InvokeAsync(() =>
            {
                node.State = node.State with { DeviceDescription = description };
                SetStage(ZWaveInterviewStage.DeviceDatabase);
            }).ConfigureAwait(false);
        }

        if (node.InterviewStage < ZWaveInterviewStage.Complete)
        {
            await SetStageAsync(ZWaveInterviewStage.Complete).ConfigureAwait(false);
        }

        if (!node.State.IsDynamicRefreshDone)
        {
            if (!network.Management.InterviewGate.IsOpenFor(node))
            {
                return false;
            }

            var before = node.State;
            await new DynamicRefresh(network, node, readsMissingSupportedReports: !_hasInterviewedCapabilities).RunAsync(cancellationToken).ConfigureAwait(false);

            // Ends as a dead interview, so that the values are read once the node is alive again; this is the only step a
            // node restored from the node cache as complete runs.
            if (WasDeadSince(before))
            {
                throw new ZWaveTransmitException(ZWaveTransmitStatus.NoAck, $"Node {node.Id} was dead while its current values were read.");
            }

            await network.InvokeAsync(() => node.State = node.State with { IsDynamicRefreshDone = true }).ConfigureAwait(false);
        }

        return true;
    }

    // A node that cannot sleep and is not known to be alive is pinged first, as zwave-js does; a failed ping makes it dead,
    // unless it sent a frame meanwhile. Unlike zwave-js, with auto route and explore, so that a node reachable only through
    // repeaters is not marked dead by a direct ping.
    private async Task PingUnlessAliveAsync(CancellationToken cancellationToken)
    {
        if (node.ProtocolInfo.CanSleep || node.Status == ZWaveNodeStatus.Alive)
        {
            return;
        }

        if (!await node.SendQueue.PingAsync(CommandEncoding.DefaultTransmitOptions, cancellationToken).ConfigureAwait(false))
        {
            throw new ZWaveTransmitException(ZWaveTransmitStatus.NoAck, $"Node {node.Id} did not acknowledge the ping before its interview.");
        }
    }

    private async Task QueryNodeInformationAsync(CancellationToken cancellationToken)
    {
        var query = 0;
        while (true)
        {
            query++;

            // RequestNodeInfo is not SendData, so it does not wait in the node's queue for the wake-up.
            if (node.ProtocolInfo.CanSleep)
            {
                await node.SendQueue.WaitUntilNotAsleepAsync(cancellationToken).ConfigureAwait(false);
            }

            var before = node.State;
            var callback = await network.Driver.SendCallbackRequestAsync(FunctionId.RequestNodeInfo, new[] { node.Id }, SerialApiCallback.NodeInfo(node.Id), immediate: false, cancellationToken).ConfigureAwait(false)
                ?? throw new ZWaveControllerException($"The Z-Wave controller did not accept RequestNodeInfo for node {node.Id}.");
            if (ApplicationFrames.TryParseNodeInformation(callback.Payload, out var information))
            {
                await ApplyNodeInformationAsync(information, cancellationToken).ConfigureAwait(false);
                return;
            }

            // A node that can sleep was probably asleep: as in zwave-js, it is marked asleep and asked again after its wake-up.
            if (node.ProtocolInfo.CanSleep)
            {
                await network.InvokeAsync(() => network.OnNotAcknowledged(node, before)).ConfigureAwait(false);
            }

            if (!node.ProtocolInfo.CanSleep || query >= NodeInfoQueries)
            {
                throw new ZWaveTransmitException(ZWaveTransmitStatus.NoAck, $"Node {node.Id} did not answer the request for its node information.");
            }
        }
    }

    // The protocol info response names no node, so a stale response would go unnoticed; the node information frame does,
    // so its device classes are the reference. On a mismatch the protocol info is read once more.
    private async Task ApplyNodeInformationAsync(NodeInformation information, CancellationToken cancellationToken)
    {
        ZWaveProtocolInfo? reread = null;
        var isMismatch = !HasDeviceClassesOf(node.ProtocolInfo, information);
        if (isMismatch)
        {
            var response = await network.Driver.SendRequestAsync(FunctionId.GetNodeProtocolInfo, new[] { node.Id }, cancellationToken).ConfigureAwait(false);
            ApplicationFrames.TryParseProtocolInfo(response.Payload, out reread);
        }

        await network.InvokeAsync(() =>
        {
            if (isMismatch)
            {
                ApplyDeviceClasses(reread, information);
            }

            var root = node.Endpoints[0];
            root.State = root.State.WithCommandClasses(information.CommandClasses);
        }).ConfigureAwait(false);
    }

    // On the dispatch loop. The listening mode is kept, as the node's status and queue depend on it. The protocol info read
    // again is the controller's reading from now on, which the node cache compares at the next connect.
    private void ApplyDeviceClasses(ZWaveProtocolInfo? reread, NodeInformation information)
    {
        var state = node.State;
        var controllerProtocolInfo = reread ?? state.ControllerProtocolInfo;
        if (!HasDeviceClassesOf(controllerProtocolInfo, information))
        {
            _logger.TryLog(
                LogLevel.Warning,
                null,
                "Node {NodeId} reports the generic device class 0x{Generic:X2} and specific 0x{Specific:X2}, the controller 0x{ControllerGeneric:X2} and 0x{ControllerSpecific:X2}; the node's device classes are used.",
                node.Id, information.GenericDeviceClass, information.SpecificDeviceClass, controllerProtocolInfo.GenericDeviceClass, controllerProtocolInfo.SpecificDeviceClass);
        }

        node.State = state with
        {
            ProtocolInfo = state.ProtocolInfo with
            {
                BasicDeviceClass = information.BasicDeviceClass,
                GenericDeviceClass = information.GenericDeviceClass,
                SpecificDeviceClass = information.SpecificDeviceClass
            },
            ControllerProtocolInfo = controllerProtocolInfo
        };
    }

    private Task SetStageAsync(ZWaveInterviewStage stage) => network.InvokeAsync(() => SetStage(stage));

    // On the dispatch loop.
    private void SetStage(ZWaveInterviewStage stage)
    {
        if (node.State.InterviewStage >= stage)
        {
            return;
        }

        // At Complete, a reinterview's new facts replace the node cache entry and the endpoints not found again are dropped.
        node.State = stage == ZWaveInterviewStage.Complete
            ? node.State with { InterviewStage = stage, HeldCacheEntry = null, RetiredEndpoints = [] }
            : node.State with { InterviewStage = stage };
        network.RequestNodeCacheSave(isImmediate: stage == ZWaveInterviewStage.Complete);
        _logger.TryLog(LogLevel.Information, null, "Node {NodeId} completed the interview stage {Stage}.", node.Id, stage);
        controller.OnInterviewStageChanged(new ZWaveInterviewStageChangedEventArgs(node, stage));
    }

    // Not decided from the current status alone: a frame the node sent after the failure marked it dead may already have
    // made it alive, and its status change then found no dead interview to requeue. Not from the status before either: a
    // node dead before the attempt that answered its ping is alive, and its failure counts as an attempt.
    private bool WasDeadSince(NodeState before) =>
        node.State.Status == ZWaveNodeStatus.Dead || node.State.DeadSequence != before.DeadSequence;

    private static bool HasDeviceClassesOf(ZWaveProtocolInfo protocolInfo, NodeInformation information) =>
        protocolInfo.GenericDeviceClass == information.GenericDeviceClass && protocolInfo.SpecificDeviceClass == information.SpecificDeviceClass;

    private static bool IsAttemptFailure(Exception exception) =>
        exception is ZWaveTransmitException or ZWaveTimeoutException or ZWaveControllerException;
}
