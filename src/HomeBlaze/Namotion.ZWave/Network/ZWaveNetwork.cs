using System.Collections.Frozen;
using System.Threading.Channels;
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
    private readonly FrameHandler _frameHandler;
    private readonly Channel<DispatchItem> _dispatch = Channel.CreateUnbounded<DispatchItem>(new UnboundedChannelOptions { SingleReader = true });
    private readonly CancellationTokenSource _stopping = new();
    private readonly CancellationToken _stoppingToken;
    private readonly Task _forwarder;
    private readonly Task _dispatchLoop;
    private volatile FrozenDictionary<byte, ZWaveNode> _nodes = FrozenDictionary<byte, ZWaveNode>.Empty;

    public ZWaveNetwork(ZWaveController controller, SerialApiDriver driver, ZWaveControllerOptions options, ILogger logger, byte ownNodeId)
    {
        _controller = controller;
        Driver = driver;
        Options = options;
        Logger = logger;
        OwnNodeId = ownNodeId;
        _frameHandler = new FrameHandler(this, controller);
        _stoppingToken = _stopping.Token;
        _forwarder = Task.Run(ForwardFramesAsync, CancellationToken.None);
        _dispatchLoop = Task.Run(DispatchLoopAsync, CancellationToken.None);
    }

    public SerialApiDriver Driver { get; }

    public ZWaveControllerOptions Options { get; }

    public byte OwnNodeId { get; }

    public ILogger Logger { get; }

    /// <summary>The nodes by node ID. Set once during the connect; the node objects are never replaced.</summary>
    public IReadOnlyDictionary<byte, ZWaveNode> Nodes => _nodes;

    /// <summary>
    /// Canceled when the network stopped: on disposal or when the connection failed. Once it is canceled,
    /// <see cref="InvokeAsync"/> fails with <see cref="CreateStoppedException"/>. Still valid after disposal.
    /// </summary>
    public CancellationToken Stopping => _stoppingToken;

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
        await InvokeAsync(() => _nodes = frozenNodes).ConfigureAwait(false);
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

        node.State = node.State with { Status = status };
        node.SendQueue.OnStatusChanged(status);
        Logger.TryLog(LogLevel.Information, null, "Node {NodeId} is {Status}.", node.Id, status);
        _controller.OnNodeStatusChanged(new ZWaveNodeStatusChangedEventArgs(node, previous, status));
    }

    /// <summary>
    /// Runs a work item on the dispatch loop, after the frames and work items queued before it. The task completes when
    /// the work item ran, and faults with its exception when it threw. Never await it from the dispatch loop.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The network was disposed.</exception>
    /// <exception cref="ZWaveConnectionException">The connection failed.</exception>
    public Task InvokeAsync(Action work)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_dispatch.Writer.TryWrite(new DispatchItem(default, work, completion)))
        {
            completion.TrySetException(CreateStoppedException());
        }

        return completion.Task;
    }

    /// <summary>
    /// Whether an exception of a send that nobody awaits only says that the network stopped, which is reported where the
    /// network stops.
    /// </summary>
    public bool IsStoppedException(Exception exception) =>
        _stoppingToken.IsCancellationRequested || exception is ObjectDisposedException or ZWaveConnectionException;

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

    private async Task ForwardFramesAsync()
    {
        await foreach (var frame in Driver.UnsolicitedFrames.ReadAllAsync(CancellationToken.None).ConfigureAwait(false))
        {
            _dispatch.Writer.TryWrite(new DispatchItem(frame, null, null));
        }

        // The driver failed or is being disposed. Its completion is awaited, so that a work item rejected from here on
        // fails with the connection failure, not with ObjectDisposedException.
        await Driver.Completion.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        _dispatch.Writer.TryComplete();
        await _stopping.CancelAsync().ConfigureAwait(false);
    }

    private async Task DispatchLoopAsync()
    {
        await foreach (var item in _dispatch.Reader.ReadAllAsync(CancellationToken.None).ConfigureAwait(false))
        {
            if (item.Work is { } work)
            {
                RunWork(work, item.Completion!);
                continue;
            }

            try
            {
                _frameHandler.Handle(item.Frame);
            }
            catch (Exception exception)
            {
                Logger.TryLog(LogLevel.Warning, exception, "Handling function 0x{Function:X2} failed.", item.Frame.Function);
            }
        }
    }

    private static void RunWork(Action work, TaskCompletionSource completion)
    {
        try
        {
            work();
            completion.TrySetResult();
        }
        catch (Exception exception)
        {
            completion.TrySetException(exception);
        }
    }

    /// <summary>
    /// Disposes the driver, then waits until the dispatch loop ran the frames and work items queued before and every send
    /// queue failed its requests. Every call returns once the network stopped.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        // The forwarder ends only when the driver's unsolicited frames complete, so the driver goes first.
        await Driver.DisposeAsync().ConfigureAwait(false);
        await _forwarder.ConfigureAwait(false);
        await _dispatchLoop.ConfigureAwait(false);
        var nodes = _nodes.Values;
        foreach (var node in nodes)
        {
            node.SendQueue.Complete();
        }

        await Task.WhenAll(nodes.Select(node => node.SendQueue.Completion)).ConfigureAwait(false);
        _stopping.Dispose();
    }
}
