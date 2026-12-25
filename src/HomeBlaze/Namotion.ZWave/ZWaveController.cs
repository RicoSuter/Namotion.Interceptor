using Microsoft.Extensions.Logging;
using Namotion.ZWave.Diagnostics;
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

    internal ZWaveController(SerialApiDriver driver, ZWaveControllerOptions options, ILogger logger, ControllerInfo info)
    {
        _logger = logger;
        _serialApiCapabilities = info.SerialApiCapabilities;
        LibraryVersion = info.LibraryVersion;
        LibraryType = info.LibraryType;
        HomeId = info.HomeId;
        OwnNodeId = info.OwnNodeId;
        Capabilities = info.Capabilities;
        HasTransmitReports = info.HasTransmitReports;
        _network = new ZWaveNetwork(this, driver, options, logger, info);
        if (options.ReadLinkDiagnostics)
        {
            LinkDiagnostics = new LinkDiagnosticsReader(_network);
        }
    }

    /// <summary>Whether the controller enabled the transmit report of SendData at the connect.</summary>
    internal bool HasTransmitReports { get; }

    /// <summary>Reads routes and neighbors; null unless <see cref="ZWaveControllerOptions.ReadLinkDiagnostics"/> is set.</summary>
    internal LinkDiagnosticsReader? LinkDiagnostics { get; }

    /// <summary>The version of the Z-Wave protocol library, such as "Z-Wave 4.05".</summary>
    public string LibraryVersion { get; }

    /// <summary>The kind of Z-Wave protocol library the controller runs, such as a static controller.</summary>
    public ZWaveLibraryType LibraryType { get; }

    /// <summary>The ID of the controller's network.</summary>
    public uint HomeId { get; }

    /// <summary>The node ID of the controller in its network.</summary>
    public byte OwnNodeId { get; }

    /// <summary>The version of the controller's Serial API application, such as "1.2".</summary>
    public string SerialApiVersion => _serialApiCapabilities.Version;

    /// <summary>The manufacturer ID of the controller, from its Serial API capabilities.</summary>
    public ushort ManufacturerId => _serialApiCapabilities.ManufacturerId;

    /// <summary>The product type of the controller, from its Serial API capabilities.</summary>
    public ushort ProductType => _serialApiCapabilities.ProductType;

    /// <summary>The product ID of the controller, from its Serial API capabilities.</summary>
    public ushort ProductId => _serialApiCapabilities.ProductId;

    public ZWaveControllerCapabilities Capabilities { get; }

    /// <summary>
    /// Whether nodes can be added and removed. <see cref="ZWaveNetworkManagementState.Unavailable"/> unless
    /// <see cref="ZWaveControllerOptions.StopNetworkManagementOnConnect"/> is set.
    /// </summary>
    public ZWaveNetworkManagementState NetworkManagementState => _network.Management.State;

    /// <summary>
    /// <see cref="NetworkManagementState"/> changed, raised like <see cref="ZWaveNetworkOperation.Changed"/>.
    /// </summary>
    public event EventHandler<EventArgs>? NetworkManagementStateChanged;

    /// <summary>Whether the controller's firmware lists the function that adds a node (0x4A).</summary>
    public bool SupportsAddNode => _network.Management.SupportsAddNode;

    /// <summary>Whether the controller's firmware lists the function that removes a node (0x4B).</summary>
    public bool SupportsRemoveNode => _network.Management.SupportsRemoveNode;

    /// <summary>Whether the controller's firmware lists the functions that remove a failed node (0x61 and 0x62).</summary>
    public bool SupportsRemoveFailedNode => _network.Management.SupportsRemoveFailedNode;

    /// <summary>
    /// The nodes of the network at the connect, including the controller's own node, and the ones
    /// <see cref="StartAddNodeAsync"/> added since, by node ID. Each returned dictionary is a snapshot: an added node is in
    /// a new one. Within the connection, a node is never removed and a node ID always means the same object. Every other
    /// change of the network, such as a removed node or a reused ID, shows only in a new connection.
    /// </summary>
    public IReadOnlyDictionary<byte, ZWaveNode> Nodes => _network.Nodes;

    /// <summary>
    /// <see cref="StartAddNodeAsync"/> added a node. Raised when the node is in <see cref="Nodes"/>, before every other event
    /// of the node and before its interview, if <see cref="StartInterview"/> was called, sends anything. Raised on the
    /// dispatch loop, one event at a time; a handler that throws is logged and the next handlers still run. A handler must
    /// not block, as it delays every other state change and event.
    /// </summary>
    public event EventHandler<ZWaveNodeAddedEventArgs>? NodeAdded;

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
    /// A node's <see cref="ZWaveNode.LinkStatistics"/> changed, with <see cref="ZWaveControllerOptions.ReadLinkDiagnostics"/>
    /// set. Raised once for the changes of a node made before it is raised, so a handler reads the snapshot then; every
    /// event of a node has the same arguments object. Raised on the dispatch loop, one event at a time; a handler that
    /// throws is logged and the next handlers still run. A handler must not block, as it delays every other state change
    /// and event.
    /// </summary>
    public event EventHandler<ZWaveLinkStatisticsChangedEventArgs>? LinkStatisticsChanged;

    /// <summary>
    /// Completes when the controller is disposed, and faults with <see cref="ZWaveConnectionException"/> when the connection fails.
    /// Each request the failure ends fails with its own <see cref="ZWaveConnectionException"/> with this failure as its inner
    /// exception.
    /// </summary>
    public Task Completion => _network.Driver.Completion;

    /// <summary>
    /// Opens the transport and reads the controller's version, identity, capabilities, node list and the protocol info of
    /// every node, which the controller answers from its memory without sending anything to the nodes. With
    /// <see cref="ZWaveControllerOptions.StopNetworkManagementOnConnect"/>, it first stops adding and removing, for at most
    /// 5 s, and connects also when the controller does not confirm it, see <see cref="NetworkManagementState"/>. With a
    /// <see cref="ZWaveControllerOptions.NodeCache"/>, then restores each cached node whose protocol info equals the
    /// controller's, at its cached <see cref="ZWaveNode.InterviewStage"/>, and saves the cache at once when it has an entry
    /// of a node that is not in the network; a cache that fails to load is ignored with a Warning.
    /// </summary>
    /// <exception cref="ArgumentNullException">The <paramref name="transport"/> or the time provider of the options is <c>null</c>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A timeout or the attempt count of the options is out of range.</exception>
    /// <exception cref="ZWaveConnectionException">
    /// The loggers could not be created or the transport could not be opened, with the original exception as the inner
    /// exception, or the connection failed during startup.
    /// </exception>
    /// <exception cref="ZWaveException">The controller did not answer as expected; the transport is closed again.</exception>
    /// <exception cref="OperationCanceledException">The <paramref name="cancellationToken"/> was canceled; the transport is closed again.</exception>
    public static Task<ZWaveController> ConnectAsync(
        IZWaveTransport transport,
        ZWaveControllerOptions? options = null,
        ILoggerFactory? loggerFactory = null,
        CancellationToken cancellationToken = default) =>
        ControllerStartup.ConnectAsync(transport, options, loggerFactory, cancellationToken);

    /// <summary>
    /// Starts interviewing the active nodes (<see cref="ZWaveControllerOptions.ActiveNodeIds"/>): the listening nodes one
    /// at a time in node ID order, each sleeping node when it wakes up. Each node continues after its last completed
    /// <see cref="ZWaveNode.InterviewStage"/>, with up to <see cref="ZWaveControllerOptions.InterviewAttempts"/> attempts;
    /// a dead node is interviewed once it is alive again. A node that <see cref="StartAddNodeAsync"/> adds later is
    /// interviewed at once. Subscribe to <see cref="InterviewStageChanged"/> and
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

    /// <summary>
    /// Makes the controller wait for a device to add without encryption, and returns once it reports that it is ready. The
    /// result is in <see cref="ZWaveNetworkOperation.Completion"/>. Commands are still sent meanwhile, but no new interview
    /// attempt or automatic refresh starts.
    /// </summary>
    /// <param name="window">
    /// How long the controller waits for a device once it is ready, at most <see cref="ZWaveNetworkOperation.MaximumWindow"/>.
    /// The wait also ends that long after the start request was sent.
    /// </param>
    /// <param name="onNodeIdAssigned">
    /// Called at most once, as soon as the controller assigned a node ID that was not in use, so that the caller can delete
    /// what it saved for an earlier node with this ID. It runs outside the dispatch loop and the controller doesn't wait for
    /// it, but an added node is not published when it throws or still runs 10 s after everything else is done. The outcome
    /// is then <see cref="ZWaveNetworkOperationOutcome.Unclear"/>. Null when nothing is saved.
    /// </param>
    /// <param name="cancellationToken">
    /// Cancels only the start. Once it returned, <see cref="ZWaveNetworkOperation.RequestStop"/> stops the operation.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="window"/> is not positive or too long.</exception>
    /// <exception cref="InvalidOperationException">
    /// <see cref="NetworkManagementState"/> is not <see cref="ZWaveNetworkManagementState.Ready"/>, the controller does not
    /// support it, or its node list differs from the IDs that this connection knows, so that a new connection is needed
    /// first. These are the listed ones at the connect, also those of nodes without protocol info, which are not in
    /// <see cref="Nodes"/>, and the added ones.
    /// </exception>
    /// <exception cref="ZWaveNetworkOperationException">
    /// The start failed or was canceled after its request may have been written. The controller is being stopped, see
    /// <see cref="ZWaveNetworkOperationException.Operation"/>. Every other exception says that nothing changed.
    /// </exception>
    /// <exception cref="ZWaveException">The node list before the start could not be read.</exception>
    /// <exception cref="ObjectDisposedException">The controller was disposed.</exception>
    /// <exception cref="OperationCanceledException">The <paramref name="cancellationToken"/> was canceled before the start request was written.</exception>
    public Task<ZWaveNetworkOperation> StartAddNodeAsync(TimeSpan window, Func<byte, Task>? onNodeIdAssigned, CancellationToken cancellationToken = default) =>
        _network.Management.StartAddNodeAsync(window, onNodeIdAssigned, cancellationToken);

    /// <summary>
    /// Makes the controller wait for a device to remove, of this or any other network, like
    /// <see cref="StartAddNodeAsync"/> for one to add, which also has the parameters and exceptions. <see cref="Nodes"/>
    /// does not change, so dispose the controller and connect again afterwards.
    /// </summary>
    public Task<ZWaveNetworkOperation> StartRemoveNodeAsync(TimeSpan window, CancellationToken cancellationToken = default) =>
        _network.Management.StartRemoveNodeAsync(window, cancellationToken);

    /// <summary>
    /// Removes a node that does not answer any more from the controller's memory, and returns once the controller accepted
    /// the removal. Before, it checks the node list, pings the node once, also while it is asleep, and asks the controller
    /// whether the node is on its failed list. The result is in <see cref="ZWaveNetworkOperation.Completion"/>, after at
    /// most 125 s; the removal cannot be stopped, and the commands queued meanwhile wait for it. <see cref="Nodes"/> does
    /// not change, so dispose the controller and connect again afterwards. The device itself still has its node ID and home
    /// ID, so it must be reset before it gets power again.
    /// </summary>
    /// <remarks>
    /// After <see cref="ZWaveNetworkOperationOutcome.Unclear"/>, also because of a lost connection or a disposal, the
    /// controller may still remove the node. Wait <see cref="ZWaveNetworkOperation.FailedNodeRemovalTimeout"/> before the
    /// next operation, also in a new connection, which doesn't know about the removal. Otherwise, an added device can get
    /// the ID of the removed node and receive its requests.
    /// </remarks>
    /// <param name="nodeId">The node ID, 1 to 232, but not the controller's own.</param>
    /// <param name="cancellationToken">Cancels only the start, and never a removal that the controller accepted.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="nodeId"/> is not 1 to 232.</exception>
    /// <exception cref="InvalidOperationException">
    /// <see cref="NetworkManagementState"/> is not <see cref="ZWaveNetworkManagementState.Ready"/>, the controller does not
    /// support it, or a check failed: the node list differs from the IDs that this connection knows, as for
    /// <see cref="StartAddNodeAsync"/>, the node is not in the network, it answered, or it is not on the failed list.
    /// </exception>
    /// <exception cref="ZWaveControllerException">The controller refused the removal, or rejected a request before it.</exception>
    /// <exception cref="ZWaveNetworkOperationException">
    /// The controller did not say whether it accepted the removal, or the start was canceled after it did. The removal may
    /// still run, see <see cref="ZWaveNetworkOperationException.Operation"/>. Every other exception says that nothing changed.
    /// </exception>
    /// <exception cref="ZWaveException">A check could not be made.</exception>
    /// <exception cref="ObjectDisposedException">The controller was disposed.</exception>
    /// <exception cref="OperationCanceledException">The <paramref name="cancellationToken"/> was canceled before the removal was written.</exception>
    public Task<ZWaveNetworkOperation> StartRemoveFailedNodeAsync(byte nodeId, CancellationToken cancellationToken = default) =>
        _network.Management.StartRemoveFailedNodeAsync(nodeId, cancellationToken);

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
            _network.Management.InterviewGate.OnInterviewOutcomeChanged(node, args.Outcome);
            _interviewScheduler?.OnInterviewOutcomeChanged(node, args.Outcome);
        }
    }

    /// <summary>
    /// On the dispatch loop, once an added node was published: raises <see cref="NodeAdded"/>, then starts its interview,
    /// which keeps the node awake when this returns.
    /// </summary>
    internal void OnNodeAdded(ZWaveNodeAddedEventArgs args)
    {
        EventInvoker.Raise(NodeAdded, this, args, _logger);

        // The lock orders this with StartInterview, which reads the nodes under it: one of the two schedules the node.
        InterviewScheduler? scheduler;
        lock (_interviewLock)
        {
            scheduler = _interviewScheduler;
        }

        scheduler?.Add(args.Node);
    }

    /// <summary>Raises <see cref="NetworkManagementStateChanged"/>; called on the dispatch loop.</summary>
    internal void OnNetworkManagementStateChanged() => EventInvoker.Raise(NetworkManagementStateChanged, this, EventArgs.Empty, _logger);

    /// <summary>Raises <see cref="LinkStatisticsChanged"/>; called on the dispatch loop.</summary>
    internal void OnLinkStatisticsChanged(ZWaveLinkStatisticsChangedEventArgs args) => EventInvoker.Raise(LinkStatisticsChanged, this, args, _logger);

    /// <summary>Raises <see cref="CommandReceived"/>; called on the dispatch loop.</summary>
    internal void OnCommandReceived(ZWaveCommandReceivedEventArgs args) => EventInvoker.Raise(CommandReceived, this, args, _logger);

    /// <summary>
    /// Ends a running operation that adds or removes a node, without waiting for a device that was already found. When the
    /// controller may still wait for a device, sends a STOP first and waits up to 5 s until it is confirmed; otherwise the
    /// next connection stops it. Stops the interview, closes the transport and stops the dispatch loop once it ran the
    /// frames and work items received before, then saves the <see cref="ZWaveControllerOptions.NodeCache"/>. Every call
    /// returns once the connection is closed and the last save completed or failed, or
    /// <see cref="ZWaveControllerOptions.NodeCacheSaveTimeout"/> passed.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        InterviewScheduler? scheduler;
        lock (_interviewLock)
        {
            _isDisposed = true;
            scheduler = _interviewScheduler;
        }

        // Started together: the STOP must not wait for the interviews, and what they send ends sooner when they are canceled.
        // Both before the network closes, so that the STOP is sent and no interview sends anything afterwards.
        var management = _network.Management.DisposeAsync();
        if (scheduler is not null)
        {
            await scheduler.DisposeAsync().ConfigureAwait(false);
        }

        await management.ConfigureAwait(false);
        await _network.DisposeAsync().ConfigureAwait(false);

        // Ends with the network: its request in flight failed with the driver and its work items with the dispatch loop.
        if (LinkDiagnostics is { } linkDiagnostics)
        {
            await linkDiagnostics.Completion.ConfigureAwait(false);
        }
    }
}
