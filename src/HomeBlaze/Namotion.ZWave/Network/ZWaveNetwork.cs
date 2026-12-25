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

    public ZWaveNetwork(ZWaveController controller, SerialApiDriver driver, ZWaveControllerOptions options, ILogger logger, ControllerInfo info)
    {
        _controller = controller;
        Driver = driver;
        Options = options;
        Logger = logger;
        Info = info;
        Management = new NetworkManagement(this);
        var frameHandler = new FrameHandler(this, controller);

        // The driver's completion is awaited before work items are rejected, so that they fail with the connection failure,
        // not with ObjectDisposedException.
        _dispatchLoop = new DispatchLoop(driver.UnsolicitedFrames, driver.Completion, frameHandler.Handle, CreateStoppedException, logger);
    }

    public SerialApiDriver Driver { get; }

    public ZWaveController Controller => _controller;

    public ZWaveControllerOptions Options { get; }

    /// <summary>What the controller reported at the connect.</summary>
    public ControllerInfo Info { get; }

    public byte OwnNodeId => Info.OwnNodeId;

    /// <summary>Adds and removes nodes.</summary>
    public NetworkManagement Management { get; }

    public ILogger Logger { get; }

    /// <summary>
    /// The nodes by node ID. Set on the dispatch loop, during the connect and by each added node, always to a new dictionary
    /// that only has more nodes: a node ID never means another node object.
    /// </summary>
    public IReadOnlyDictionary<byte, ZWaveNode> Nodes => _nodes;

    /// <summary>
    /// The node IDs in use as far as this connection knows: the ones the controller listed at the connect, also those
    /// without protocol info, which are not in <see cref="Nodes"/>, and the added ones.
    /// </summary>
    public IEnumerable<byte> KnownNodeIds => Info.NodeIds.Union(_nodes.Keys);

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
            var protocolInfo = await ProtocolInfoReader.ReadAsync(Driver, nodeId, cancellationToken).ConfigureAwait(false);
            if (protocolInfo is null)
            {
                Logger.TryLog(LogLevel.Warning, null, "The Z-Wave controller lists node {NodeId} but has no protocol info for it; the node is ignored.", nodeId);
                continue;
            }

            nodes[nodeId] = new ZWaveNode(this, nodeId, protocolInfo, GetInitialStatus(nodeId, protocolInfo));
        }

        // On the dispatch loop, so that every frame it handles afterwards sees the nodes.
        var frozenNodes = nodes.ToFrozenDictionary();
        await InvokeAsync(() =>
        {
            SetNodes(frozenNodes);
            AreNodesInitialized = true;
        }).ConfigureAwait(false);
        foreach (var node in frozenNodes.Values)
        {
            node.SendQueue.Start();
        }
    }

    /// <summary>On the dispatch loop: replaces <see cref="Nodes"/>, see there for what may change.</summary>
    public void SetNodes(FrozenDictionary<byte, ZWaveNode> nodes) => _nodes = nodes;

    /// <summary>
    /// Whether the network sends frames to the node on its own: not to the controller itself, and, when
    /// <see cref="ZWaveControllerOptions.ActiveNodeIds"/> is set, only to its nodes and the added ones.
    /// </summary>
    public bool IsActive(ZWaveNode node) => node.Id != OwnNodeId && (node.IsAdded || (Options.ActiveNodeIds?.Contains(node.Id) ?? true));

    /// <summary>On the dispatch loop: the node acknowledged a command.</summary>
    public void OnTransmitted(ZWaveNode node) =>
        SetStatus(node, node.ProtocolInfo.CanSleep ? ZWaveNodeStatus.Awake : ZWaveNodeStatus.Alive);

    /// <summary>
    /// On the dispatch loop: the node acknowledged a command; counts the transmission of <paramref name="result"/>, then
    /// applies <see cref="OnTransmitted(ZWaveNode)"/>.
    /// </summary>
    public void OnTransmitted(ZWaveNode node, SendDataResult result)
    {
        node.Link?.OnTransmitted(result.TransmitStatus, result.Report);
        OnTransmitted(node);
    }

    /// <summary>
    /// On the dispatch loop: the node did not receive an attempt of a command that the controller accepted; counts it as a
    /// transmit failure, and as a command failure when <paramref name="isCommandFailure"/> says it was the last attempt.
    /// The status change of a NoAck is <see cref="OnNotAcknowledged"/>.
    /// </summary>
    public static void OnTransmitFailed(ZWaveNode node, SendDataResult result, bool isCommandFailure)
    {
        if (node.Link is { } link)
        {
            link.OnTransmitted(result.TransmitStatus, result.Report);
            if (isCommandFailure)
            {
                link.OnCommandFailed();
            }
        }
    }

    /// <summary>On the dispatch loop: the node acknowledged a Get but sent no report in time.</summary>
    public static void OnResponseTimeout(ZWaveNode node) => node.Link?.OnResponseTimeout();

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
    /// before the transmission; a plain report that crossed the transmission does not keep it awake. The transmission is
    /// counted when the controller accepted it; <paramref name="result"/> is the default, which is not accepted, when the
    /// send threw.
    /// </summary>
    public void OnSentToSleep(ZWaveNode node, NodeState before, SendDataResult result)
    {
        if (result.IsAccepted)
        {
            node.Link?.OnTransmitted(result.TransmitStatus, result.Report);
        }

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
    /// and restores the nodes it knows, see <see cref="NodeCacheLoader.OpenAsync"/>, then saves it at once when it has an
    /// entry of a node that is not in the network; does nothing without a cache.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The network was disposed.</exception>
    /// <exception cref="ZWaveConnectionException">The connection failed.</exception>
    /// <exception cref="OperationCanceledException">The <paramref name="cancellationToken"/> was canceled.</exception>
    public async Task OpenNodeCacheAsync(uint homeId, CancellationToken cancellationToken)
    {
        (_nodeCacheWriter, var hasRemovedNodes) = await NodeCacheLoader.OpenAsync(this, homeId, cancellationToken).ConfigureAwait(false);
        if (hasRemovedNodes)
        {
            await InvokeAsync(() => RequestNodeCacheSave(isImmediate: true)).ConfigureAwait(false);
        }
    }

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
    /// Queues a work item on the dispatch loop like <see cref="InvokeAsync"/> without waiting for it. Returns false, and the
    /// work item never runs, once the network stopped.
    /// </summary>
    public bool TryPost(Action work) => _dispatchLoop.TryPost(work);

    /// <summary>
    /// On the dispatch loop: the node's <see cref="ZWaveNode.LinkStatistics"/> changed. Queues one work item that raises
    /// <see cref="ZWaveController.LinkStatisticsChanged"/> unless one is queued already, so the changes made before it runs
    /// raise one event. Does nothing once the network stopped.
    /// </summary>
    public void OnLinkStatisticsChanged(ZWaveNode node)
    {
        if (node.RaiseLinkStatisticsChanged is { } raise && node.TryMarkLinkStatisticsChangePending())
        {
            _dispatchLoop.TryPost(raise);
        }
    }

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
    public Exception CreateStoppedException()
    {
        // Not from the driver's Completion: the driver fails its requests before Completion faults, so code that reacts to a
        // failed request would otherwise report a lost connection as a disposal.
        return Driver.Failure is { } failure
            ? new ZWaveConnectionException(failure.Message, failure)
            : new ObjectDisposedException(nameof(ZWaveController));
    }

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
