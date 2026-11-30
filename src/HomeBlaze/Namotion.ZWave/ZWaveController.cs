using System.Collections.Frozen;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.ZWave.Network;
using Namotion.ZWave.SerialApi;
using Namotion.ZWave.Transport;

namespace Namotion.ZWave;

/// <summary>
/// A connection to a Z-Wave controller. One instance is one connection: when <see cref="Completion"/> faults, the
/// instance starts closing its transport by itself. Dispose it before connecting again with a new instance:
/// <see cref="DisposeAsync"/> completes once the transport is closed, so the serial port is free again.
/// </summary>
public sealed class ZWaveController : IAsyncDisposable
{
    private readonly SerialApiCapabilities _serialApiCapabilities;
    private readonly ZWaveNetwork _network;
    private readonly ILogger _logger;
    private readonly Lock _interviewLock = new();
    private volatile InterviewScheduler? _interviewScheduler;
    private bool _isDisposed;

    private ZWaveController(SerialApiDriver driver, ZWaveControllerOptions options, ILogger logger, ControllerInfo info)
    {
        _logger = logger;
        _serialApiCapabilities = info.SerialApiCapabilities;
        LibraryVersion = info.LibraryVersion;
        LibraryType = info.LibraryType;
        HomeId = info.HomeId;
        OwnNodeId = info.OwnNodeId;
        Capabilities = info.Capabilities;
        _network = new ZWaveNetwork(this, driver, options, logger, info.OwnNodeId);
    }

    /// <summary>The version of the Z-Wave protocol library, such as "Z-Wave 4.05".</summary>
    public string LibraryVersion { get; }

    public ZWaveLibraryType LibraryType { get; }

    /// <summary>The ID of the controller's network.</summary>
    public uint HomeId { get; }

    /// <summary>The node ID of the controller in its network.</summary>
    public byte OwnNodeId { get; }

    /// <summary>The version of the controller's Serial API application, such as "1.2".</summary>
    public string SerialApiVersion => _serialApiCapabilities.Version;

    public ushort ManufacturerId => _serialApiCapabilities.ManufacturerId;

    public ushort ProductType => _serialApiCapabilities.ProductType;

    public ushort ProductId => _serialApiCapabilities.ProductId;

    public ZWaveControllerCapabilities Capabilities { get; }

    /// <summary>
    /// The nodes of the network, including the controller's own node, by node ID. A node object stays the same for the
    /// lifetime of the connection.
    /// </summary>
    public IReadOnlyDictionary<byte, ZWaveNode> Nodes => _network.Nodes;

    /// <summary>
    /// A node's status changed. Raised on the dispatch loop, one event at a time; a handler that throws is logged and the
    /// next handlers still run. A handler must not block, as it delays every other state change and event.
    /// </summary>
    public event EventHandler<ZWaveNodeStatusChangedEventArgs>? NodeStatusChanged;

    /// <summary>
    /// A node sent a command, as <see cref="ZWaveNode.CommandReceived"/> describes; raised right after the node's event.
    /// Raised on the dispatch loop, one event at a time; a handler that throws is logged and the next handlers still run. A
    /// handler must not block, as it delays every other state change and event.
    /// </summary>
    public event EventHandler<ZWaveCommandReceivedEventArgs>? CommandReceived;

    /// <summary>
    /// A node completed a stage of its interview, see <see cref="StartInterview"/>, or a reinterview lowered its stage to
    /// <see cref="ZWaveInterviewStage.ProtocolInfo"/> when it discarded the node's facts (see
    /// <see cref="ZWaveNode.ReinterviewAsync"/>). Raised on the dispatch loop, one event at a time; a handler that throws is
    /// logged and the next handlers still run. A handler must not block, as it delays every other state change and event.
    /// </summary>
    public event EventHandler<ZWaveInterviewStageChangedEventArgs>? InterviewStageChanged;

    /// <summary>
    /// A node's <see cref="ZWaveNode.InterviewOutcome"/> changed; raised after the <see cref="InterviewStageChanged"/> or
    /// <see cref="NodeStatusChanged"/> event of the same change. Raised on the dispatch loop, one event at a time; a handler
    /// that throws is logged and the next handlers still run. A handler must not block, as it delays every other state
    /// change and event.
    /// </summary>
    public event EventHandler<ZWaveInterviewOutcomeChangedEventArgs>? InterviewOutcomeChanged;

    /// <summary>
    /// Completes when the controller is disposed, and faults with <see cref="ZWaveConnectionException"/> when the connection fails.
    /// Each request the failure ends fails with its own <see cref="ZWaveConnectionException"/> with this failure as its inner
    /// exception.
    /// </summary>
    public Task Completion => _network.Driver.Completion;

    /// <summary>
    /// Opens the transport and reads the controller's version, identity, capabilities, node list and the protocol info of
    /// every node, which the controller answers from its memory without sending anything to the nodes. With a
    /// <see cref="ZWaveControllerOptions.NodeCache"/>, then restores each cached node whose protocol info equals the
    /// controller's, at its cached <see cref="ZWaveNode.InterviewStage"/>; a cache that fails to load is ignored with a
    /// Warning.
    /// </summary>
    /// <exception cref="ArgumentNullException">The <paramref name="transport"/> or the time provider of the options is <c>null</c>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A timeout or the attempt count of the options is out of range.</exception>
    /// <exception cref="ZWaveConnectionException">
    /// The loggers could not be created or the transport could not be opened, with the original exception as the inner
    /// exception, or the connection failed during startup.
    /// </exception>
    /// <exception cref="ZWaveException">The controller did not answer as expected; the transport is closed again.</exception>
    /// <exception cref="OperationCanceledException">The <paramref name="cancellationToken"/> was canceled; the transport is closed again.</exception>
    public static async Task<ZWaveController> ConnectAsync(
        IZWaveTransport transport,
        ZWaveControllerOptions? options = null,
        ILoggerFactory? loggerFactory = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(transport);
        options ??= new ZWaveControllerOptions();
        options.Validate();
        if (options.ActiveNodeIds is { } activeNodeIds and not FrozenSet<byte>)
        {
            // A snapshot, so that a caller that changes its set afterwards cannot change it under the dispatch loop.
            options = options with { ActiveNodeIds = activeNodeIds.ToFrozenSet() };
        }
        // Before the transport is opened, so that a factory that throws, such as one disposed at shutdown, leaves no stream open.
        var (driverLogger, logger) = ControllerStartup.CreateLoggers(transport, loggerFactory ?? NullLoggerFactory.Instance);

        var stream = await ControllerStartup.OpenAsync(transport, cancellationToken).ConfigureAwait(false);
        var driver = new SerialApiDriver(stream, options, driverLogger);
        ZWaveController? controller = null;
        try
        {
            driver.Start();
            var info = await ControllerStartup.ReadInfoAsync(driver, cancellationToken).ConfigureAwait(false);

            controller = new ZWaveController(driver, options, logger, info);
            await controller._network.InitializeNodesAsync(info.NodeIds, cancellationToken).ConfigureAwait(false);
            await DeviceDescriptionLookup.ApplyOwnIdentityAsync(controller._network, info.SerialApiCapabilities.ManufacturerId, info.SerialApiCapabilities.ProductType, info.SerialApiCapabilities.ProductId).ConfigureAwait(false);
            await controller._network.OpenNodeCacheAsync(info.HomeId, cancellationToken).ConfigureAwait(false);

            logger.TryLog(
                LogLevel.Information,
                null,
                "Connected to Z-Wave controller {LibraryVersion} with home ID 0x{HomeId:X8}, node ID {OwnNodeId} and {NodeCount} nodes.",
                info.LibraryVersion, info.HomeId, info.OwnNodeId, controller.Nodes.Count);

            return controller;
        }
        catch
        {
            // Disposing the controller disposes the driver too.
            await (controller?.DisposeAsync() ?? driver.DisposeAsync()).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// Starts interviewing the active nodes (<see cref="ZWaveControllerOptions.ActiveNodeIds"/>): the listening nodes one
    /// at a time in node ID order, each sleeping node when it wakes up. Each node continues after its last completed
    /// <see cref="ZWaveNode.InterviewStage"/>, with up to <see cref="ZWaveControllerOptions.InterviewAttempts"/> attempts;
    /// a dead node is interviewed once it is alive again. Subscribe to <see cref="InterviewStageChanged"/> and
    /// <see cref="CommandReceived"/> first, as the interview raises them. Calling it again does nothing.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The controller was disposed.</exception>
    public void StartInterview()
    {
        lock (_interviewLock)
        {
            ObjectDisposedException.ThrowIf(_isDisposed, this);
            if (_interviewScheduler is not null)
            {
                return;
            }

            var scheduler = new InterviewScheduler(_network, this);
            _interviewScheduler = scheduler;
            scheduler.Start();
        }
    }

    /// <summary>The scheduler of the started interview, or null when <see cref="StartInterview"/> was not called.</summary>
    /// <exception cref="ObjectDisposedException">The controller was disposed.</exception>
    internal InterviewScheduler? GetInterviewScheduler()
    {
        lock (_interviewLock)
        {
            ObjectDisposedException.ThrowIf(_isDisposed, this);
            return _interviewScheduler;
        }
    }

    /// <summary>The nodes, the dispatch loop and the sending of this connection.</summary>
    internal ZWaveNetwork Network => _network;

    /// <summary>
    /// Raises <see cref="NodeStatusChanged"/>, then lets the interview react, such as requeue a node that is alive again,
    /// so that the outcome change follows the status change; called on the dispatch loop.
    /// </summary>
    internal void OnNodeStatusChanged(ZWaveNodeStatusChangedEventArgs args)
    {
        EventInvoker.Raise(NodeStatusChanged, this, args, _logger);
        _interviewScheduler?.OnNodeStatusChanged(args.Node, args.Status);
        UpdateInterviewOutcome(args.Node);
    }

    /// <summary>Raises <see cref="InterviewStageChanged"/>; called on the dispatch loop.</summary>
    internal void OnInterviewStageChanged(ZWaveInterviewStageChangedEventArgs args)
    {
        EventInvoker.Raise(InterviewStageChanged, this, args, _logger);
        UpdateInterviewOutcome(args.Node);
    }

    /// <summary>
    /// On the dispatch loop, after a change of the node's interview stage, status or interview progress: raises
    /// <see cref="InterviewOutcomeChanged"/> when its <see cref="ZWaveNode.InterviewOutcome"/> changed.
    /// </summary>
    internal void UpdateInterviewOutcome(ZWaveNode node)
    {
        if (InterviewOutcomes.Update(node) is { } args)
        {
            EventInvoker.Raise(InterviewOutcomeChanged, this, args, _logger);
            _interviewScheduler?.OnInterviewOutcomeChanged(node, args.Outcome);
        }
    }

    /// <summary>Raises <see cref="CommandReceived"/>; called on the dispatch loop.</summary>
    internal void OnCommandReceived(ZWaveCommandReceivedEventArgs args) => EventInvoker.Raise(CommandReceived, this, args, _logger);

    /// <summary>
    /// Stops the interview, closes the transport and stops the dispatch loop once it ran the frames and work items received
    /// before, then saves the <see cref="ZWaveControllerOptions.NodeCache"/>. Every call returns once the connection is
    /// closed and the last save completed or failed, or <see cref="ZWaveControllerOptions.NodeCacheSaveTimeout"/> passed.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        InterviewScheduler? scheduler;
        lock (_interviewLock)
        {
            _isDisposed = true;
            scheduler = _interviewScheduler;
        }

        // First, so that no interview sends anything once the network is closing.
        if (scheduler is not null)
        {
            await scheduler.DisposeAsync().ConfigureAwait(false);
        }

        await _network.DisposeAsync().ConfigureAwait(false);
    }
}
