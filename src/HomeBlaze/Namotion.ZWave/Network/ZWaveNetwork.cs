using System.Collections.Frozen;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Namotion.ZWave.SerialApi;

namespace Namotion.ZWave.Network;

/// <summary>
/// The nodes of one connection, and the dispatch loop that applies every state change and raises every event. The
/// network stops when its driver fails or is disposed.
/// </summary>
internal sealed class ZWaveNetwork : IAsyncDisposable
{
    private readonly ILogger _logger;
    private readonly Channel<DispatchItem> _dispatch = Channel.CreateUnbounded<DispatchItem>(new UnboundedChannelOptions { SingleReader = true });
    private readonly CancellationTokenSource _stopping = new();
    private readonly CancellationToken _stoppingToken;
    private readonly Task _forwarder;
    private readonly Task _dispatchLoop;
    private volatile FrozenDictionary<byte, ZWaveNode> _nodes = FrozenDictionary<byte, ZWaveNode>.Empty;

    public ZWaveNetwork(SerialApiDriver driver, ZWaveControllerOptions options, ILogger logger, byte ownNodeId)
    {
        Driver = driver;
        Options = options;
        _logger = logger;
        OwnNodeId = ownNodeId;
        _stoppingToken = _stopping.Token;
        _forwarder = Task.Run(ForwardFramesAsync, CancellationToken.None);
        _dispatchLoop = Task.Run(DispatchLoopAsync, CancellationToken.None);
    }

    public SerialApiDriver Driver { get; }

    public ZWaveControllerOptions Options { get; }

    public byte OwnNodeId { get; }

    /// <summary>The nodes by node ID. Set once during the connect; the node objects are never replaced.</summary>
    public IReadOnlyDictionary<byte, ZWaveNode> Nodes => _nodes;

    /// <summary>
    /// Canceled when the network stopped: on disposal or when the connection failed. Once it is canceled,
    /// <see cref="InvokeAsync"/> fails with <see cref="CreateStoppedException"/>. Still valid after disposal.
    /// </summary>
    public CancellationToken Stopping => _stoppingToken;

    /// <summary>
    /// Reads the protocol info of every node from the controller's memory and creates the nodes. A node the controller
    /// has no protocol info for (generic device class 0) is left out with a Warning.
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
                    _logger.TryLog(LogLevel.Warning, null, "The Z-Wave controller lists node {NodeId} but has no protocol info for it; the node is ignored.", nodeId);
                    continue;
                }

                throw new ZWaveException($"The Z-Wave controller sent an invalid response to GetNodeProtocolInfo for node {nodeId}.");
            }

            nodes[nodeId] = new ZWaveNode(this, nodeId, protocolInfo, GetInitialStatus(nodeId, protocolInfo));
        }

        // On the dispatch loop, so that every frame it handles afterwards sees the nodes.
        var frozenNodes = nodes.ToFrozenDictionary();
        await InvokeAsync(() => _nodes = frozenNodes).ConfigureAwait(false);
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

    /// <summary>The exception that requests fail with once the network stopped: the connection failure, or disposal.</summary>
    public Exception CreateStoppedException() =>
        Driver.Completion.Exception?.InnerException ?? new ObjectDisposedException(nameof(ZWaveController));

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
                HandleFrame(item.Frame);
            }
            catch (Exception exception)
            {
                _logger.TryLog(LogLevel.Warning, exception, "Handling function 0x{Function:X2} failed.", item.Frame.Function);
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

    private void HandleFrame(DataFrame frame)
    {
        if (_logger.TryIsEnabled(LogLevel.Trace))
        {
            _logger.TryLog(LogLevel.Trace, null, "Received function 0x{Function:X2}: {Payload}.", frame.Function, Convert.ToHexString(frame.Payload));
        }
    }

    /// <summary>
    /// Disposes the driver, then waits until the dispatch loop ran the frames and work items queued before. Every call
    /// returns once the network stopped.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        // The forwarder ends only when the driver's unsolicited frames complete, so the driver goes first.
        await Driver.DisposeAsync().ConfigureAwait(false);
        await _forwarder.ConfigureAwait(false);
        await _dispatchLoop.ConfigureAwait(false);
        _stopping.Dispose();
    }
}
