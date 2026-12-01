using System.Collections.Frozen;
using Microsoft.Extensions.Logging;
using Namotion.ZWave.SerialApi;

namespace Namotion.ZWave.Network;

/// <summary>
/// The nodes of one connection, the dispatch loop that applies every state change and raises every event, and one send
/// queue per node. The network stops when its driver fails or is disposed.
/// </summary>
internal sealed class ZWaveNetwork : IAsyncDisposable
{
    private readonly ZWaveController _controller;
    private readonly DispatchLoop _dispatchLoop;
    private volatile FrozenDictionary<byte, ZWaveNode> _nodes = FrozenDictionary<byte, ZWaveNode>.Empty;
    private volatile NodeCacheWriter? _nodeCacheWriter;

    public ZWaveNetwork(ZWaveController controller, SerialApiDriver driver, ZWaveControllerOptions options, ILogger logger, byte ownNodeId)
    {
        _controller = controller;
        Driver = driver;
        Options = options;
        Logger = logger;
        OwnNodeId = ownNodeId;
        var frameHandler = new FrameHandler(this, controller);

        // The driver's completion is awaited before work items are rejected, so that they fail with the connection failure,
        // not with ObjectDisposedException.
        _dispatchLoop = new DispatchLoop(driver.UnsolicitedFrames, driver.Completion, frameHandler.Handle, CreateStoppedException, logger);
    }

    public SerialApiDriver Driver { get; }

    public ZWaveController Controller => _controller;

    public ZWaveControllerOptions Options { get; }

    public byte OwnNodeId { get; }

    public ILogger Logger { get; }

    /// <summary>The nodes by node ID. Set once during the connect; the node objects are never replaced.</summary>
    public IReadOnlyDictionary<byte, ZWaveNode> Nodes => _nodes;

    /// <summary>Whether <see cref="Nodes"/> was set; read on the dispatch loop, where it is set.</summary>
    public bool AreNodesInitialized { get; private set; }

    /// <summary>
    /// Canceled when the network stopped: on disposal or when the connection failed. Once it is canceled,
    /// <see cref="InvokeAsync"/> fails with <see cref="CreateStoppedException"/>. Still valid after disposal.
    /// </summary>
    public CancellationToken Stopping => _dispatchLoop.Stopping;

    /// <summary>
    /// Reads the protocol info of every node from the controller's memory, creates the nodes and starts their send queues.
    /// A node the controller has no protocol info for (generic device class 0) is left out with a Warning.
    /// </summary>
    /// <exception cref="ZWaveException">A response was invalid.</exception>
    public async Task InitializeNodesAsync(IReadOnlyList<byte> nodeIds, CancellationToken cancellationToken)
    {
        var nodes = new Dictionary<byte, ZWaveNode>(nodeIds.Count);
        foreach (var nodeId in nodeIds)
        {
            var response = await Driver.SendRequestAsync(FunctionId.GetNodeProtocolInfo, new[] { nodeId }, cancellationToken).ConfigureAwait(false);
            if (!ApplicationFrames.TryParseProtocolInfo(response.Payload, out var protocolInfo))
            {
                if (response.Payload.Length >= 5 && response.Payload[4] == 0)
                {
                    Logger.TryLog(LogLevel.Warning, null, "The Z-Wave controller lists node {NodeId} but has no protocol info for it; the node is ignored.", nodeId);
                    continue;
                }

                throw new ZWaveException($"The Z-Wave controller sent an invalid response to GetNodeProtocolInfo for node {nodeId}.");
            }

            nodes[nodeId] = new ZWaveNode(this, nodeId, protocolInfo, GetInitialStatus(nodeId, protocolInfo));
        }

        // On the dispatch loop, so that every frame it handles afterwards sees the nodes.
        var frozenNodes = nodes.ToFrozenDictionary();
        await InvokeAsync(() =>
        {
            _nodes = frozenNodes;
            AreNodesInitialized = true;
        }).ConfigureAwait(false);
        foreach (var node in frozenNodes.Values)
        {
            node.SendQueue.Start();
        }
    }

    /// <summary>
    /// Whether the network sends frames to the node on its own: not to the controller itself, and only to the nodes of
    /// <see cref="ZWaveControllerOptions.ActiveNodeIds"/> when it is set.
    /// </summary>
    public bool IsActive(ZWaveNode node) => node.Id != OwnNodeId && (Options.ActiveNodeIds?.Contains(node.Id) ?? true);

    /// <summary>On the dispatch loop: the node acknowledged a command.</summary>
    public void OnTransmitted(ZWaveNode node) =>
        SetStatus(node, node.ProtocolInfo.CanSleep ? ZWaveNodeStatus.Awake : ZWaveNodeStatus.Alive);

    /// <summary>
    /// On the dispatch loop: the node acknowledged no attempt of a command. <paramref name="before"/> is its state before
    /// the last attempt; when it sent a frame since, the status is left as it is. Otherwise a node that can sleep becomes
    /// <see cref="ZWaveNodeStatus.Asleep"/>, and every other node becomes <see cref="ZWaveNodeStatus.Dead"/> and its queue
    /// fails the requests queued so far without sending them. Returns whether a node that can sleep missed the attempt
    /// only because it was asleep: it is asleep now, or it sent a wake-up signal since.
    /// </summary>
    public bool OnNotAcknowledged(ZWaveNode node, NodeState before)
    {
        var state = node.State;
        if (state.ActivitySequence == before.ActivitySequence)
        {
            if (node.ProtocolInfo.CanSleep)
            {
                SetStatus(node, ZWaveNodeStatus.Asleep);
            }
            else
            {
                // Marked first, so that a request a status handler queues on the Dead event is sent.
                node.SendQueue.RejectQueued();
                SetStatus(node, ZWaveNodeStatus.Dead);
            }
        }

        return node.ProtocolInfo.CanSleep
            && (node.State.Status == ZWaveNodeStatus.Asleep || state.WakeUpSequence != before.WakeUpSequence);
    }

    /// <summary>
    /// On the dispatch loop: Wake Up No More Information was sent to the node, whatever the result. The node becomes
    /// <see cref="ZWaveNodeStatus.Asleep"/> unless it sent a wake-up signal since <paramref name="before"/>, its state
    /// before the transmission; a plain report that crossed the transmission does not keep it awake.
    /// </summary>
    public void OnSentToSleep(ZWaveNode node, NodeState before)
    {
        if (node.State.WakeUpSequence == before.WakeUpSequence)
        {
            SetStatus(node, ZWaveNodeStatus.Asleep);
        }
    }

    /// <summary>
    /// On the dispatch loop: the node sent a frame. Counts it in <see cref="NodeState.ActivitySequence"/>, and in
    /// <see cref="NodeState.WakeUpSequence"/> when <paramref name="isWakeUpSignal"/> is set. A node that cannot sleep
    /// becomes <see cref="ZWaveNodeStatus.Alive"/>, and a node that can becomes <see cref="ZWaveNodeStatus.Awake"/> on a
    /// wake-up signal.
    /// </summary>
    public void OnFrameReceived(ZWaveNode node, bool isWakeUpSignal)
    {
        var state = node.State;
        node.State = state with
        {
            ActivitySequence = state.ActivitySequence + 1,
            WakeUpSequence = isWakeUpSignal ? state.WakeUpSequence + 1 : state.WakeUpSequence
        };
        if (!node.ProtocolInfo.CanSleep)
        {
            SetStatus(node, ZWaveNodeStatus.Alive);
        }
        else if (isWakeUpSignal && state.Status == ZWaveNodeStatus.Awake)
        {
            // The frame may be the first that shows that the node supports Wake Up, and without a status change, an idle
            // queue would not check again whether to send it to sleep.
            node.SendQueue.OnStatusChanged(ZWaveNodeStatus.Awake);
        }
        else if (isWakeUpSignal)
        {
            SetStatus(node, ZWaveNodeStatus.Awake);
        }
    }

    private void SetStatus(ZWaveNode node, ZWaveNodeStatus status)
    {
        var previous = node.State.Status;
        if (previous == status || node.Id == OwnNodeId)
        {
            return;
        }

        var state = node.State;
        node.State = state with
        {
            Status = status,
            DeadSequence = status == ZWaveNodeStatus.Dead ? state.DeadSequence + 1 : state.DeadSequence
        };
        node.SendQueue.OnStatusChanged(status);
        Logger.TryLog(LogLevel.Information, null, "Node {NodeId} is {Status}.", node.Id, status);
        _controller.OnNodeStatusChanged(new ZWaveNodeStatusChangedEventArgs(node, previous, status));
    }

    /// <summary>
    /// On the dispatch loop: saves the node cache with the current state of the nodes, after a cached fact changed, such
    /// as an interview stage, a command class version or a capability report, once no further change came for
    /// <see cref="NodeCacheWriter.SaveDelay"/>, or without the delay when <paramref name="isImmediate"/> is set; does nothing
    /// without a cache.
    /// </summary>
    public void RequestNodeCacheSave(bool isImmediate = false) => _nodeCacheWriter?.RequestSave(isImmediate);

    /// <summary>
    /// Replaces the endpoint's state with the result of <paramref name="update"/> on the dispatch loop and saves the node
    /// cache, for an interview result.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The network was disposed.</exception>
    /// <exception cref="ZWaveConnectionException">The connection failed.</exception>
    public Task UpdateEndpointAsync(ZWaveEndpoint endpoint, Func<EndpointState, EndpointState> update) =>
        InvokeAsync(() =>
        {
            endpoint.State = update(endpoint.State);
            RequestNodeCacheSave();
        });

    /// <summary>
    /// After <see cref="InitializeNodesAsync"/> and before the interview: loads <see cref="ZWaveControllerOptions.NodeCache"/>
    /// and restores the nodes it knows, see <see cref="NodeCacheLoader.OpenAsync"/>; does nothing without a cache.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The network was disposed.</exception>
    /// <exception cref="ZWaveConnectionException">The connection failed.</exception>
    /// <exception cref="OperationCanceledException">The <paramref name="cancellationToken"/> was canceled.</exception>
    public async Task OpenNodeCacheAsync(uint homeId, CancellationToken cancellationToken) =>
        _nodeCacheWriter = await NodeCacheLoader.OpenAsync(this, homeId, cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Runs a work item on the dispatch loop, after the work items queued before it and after every frame the driver read
    /// before the call, so that a decision on a driver result sees the frames that preceded that result on the line. The
    /// task completes when the work item ran, and faults with its exception when it threw. Never await it from the dispatch
    /// loop.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The network was disposed.</exception>
    /// <exception cref="ZWaveConnectionException">The connection failed.</exception>
    public Task InvokeAsync(Action work) => _dispatchLoop.InvokeAsync(work);

    /// <summary>
    /// Whether an exception of a send that nobody awaits only says that the network stopped, which is reported where the
    /// network stops.
    /// </summary>
    public bool IsStoppedException(Exception exception) =>
        Stopping.IsCancellationRequested || exception is ObjectDisposedException or ZWaveConnectionException;

    /// <summary>
    /// A new exception for a request that fails because the network stopped: a <see cref="ZWaveConnectionException"/>
    /// around the connection failure of <see cref="ZWaveController.Completion"/>, or an <see cref="ObjectDisposedException"/>.
    /// </summary>
    public Exception CreateStoppedException() =>
        Driver.Completion.Exception?.InnerException is { } failure
            ? new ZWaveConnectionException(failure.Message, failure)
            : new ObjectDisposedException(nameof(ZWaveController));

    private ZWaveNodeStatus GetInitialStatus(byte nodeId, ZWaveProtocolInfo protocolInfo)
    {
        if (nodeId == OwnNodeId)
        {
            return ZWaveNodeStatus.Alive;
        }

        // As zwave-js does, a node that can sleep is assumed to start asleep.
        return protocolInfo.CanSleep ? ZWaveNodeStatus.Asleep : ZWaveNodeStatus.Unknown;
    }

    /// <summary>
    /// Disposes the driver, then waits until the dispatch loop ran the frames and work items queued before and every send
    /// queue failed its requests, then saves the node cache with the final state. Every call returns once the network
    /// stopped and the last save completed or failed, or <see cref="ZWaveControllerOptions.NodeCacheSaveTimeout"/> passed.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        // The dispatch loop ends only when the driver's unsolicited frames complete, so the driver goes first.
        await Driver.DisposeAsync().ConfigureAwait(false);
        await _dispatchLoop.Completion.ConfigureAwait(false);
        var nodes = _nodes.Values;
        foreach (var node in nodes)
        {
            node.SendQueue.Complete();
        }

        await Task.WhenAll(nodes.Select(node => node.SendQueue.Completion)).ConfigureAwait(false);
        _dispatchLoop.Dispose();

        // Last, so that the saved state is final.
        if (_nodeCacheWriter is { } writer)
        {
            await writer.CompleteAsync().ConfigureAwait(false);
        }
    }
}
