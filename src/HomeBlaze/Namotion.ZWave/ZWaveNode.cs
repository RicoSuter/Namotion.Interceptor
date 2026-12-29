using System.Collections.Immutable;
using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.DeviceDatabase;
using Namotion.ZWave.Diagnostics;
using Namotion.ZWave.Network;

namespace Namotion.ZWave;

/// <summary>
/// A node of the network. Within a connection, a node ID always means the same object, also after the node left the network
/// or its ID was assigned to another device, so subscriptions on it stay valid; its properties read immutable snapshots that
/// the controller replaces on its dispatch loop.
/// </summary>
public sealed class ZWaveNode
{
    private volatile NodeState _state;
    private int _isLinkStatisticsChangePending;

    // Clears the pending mark and raises ZWaveController.LinkStatisticsChanged; created once, null without link diagnostics.
    private readonly Action? _raiseLinkStatisticsChanged;

    internal ZWaveNode(ZWaveNetwork network, byte id, ZWaveProtocolInfo protocolInfo, ZWaveNodeStatus status)
    {
        Network = network;
        Id = id;
        // The protocol info was just read; the controller itself needs no interview.
        var stage = id == network.OwnNodeId ? ZWaveInterviewStage.Complete : ZWaveInterviewStage.ProtocolInfo;
        var state = new NodeState(protocolInfo, protocolInfo, status, [new ZWaveEndpoint(this, 0)], InterviewStage: stage);
        _state = state with { InterviewOutcome = InterviewOutcomes.Compute(state) };
        Warnings = new WarningLimiter(network.Options.TimeProvider, WarningLimiter.OneMinute);
        SendQueue = new NodeSendQueue(network, this);
        if (network.Options.ReadLinkDiagnostics)
        {
            var args = new ZWaveLinkStatisticsChangedEventArgs(this);
            _raiseLinkStatisticsChanged = () =>
            {
                // Cleared before the handlers run, so that a change they cause raises another event.
                Volatile.Write(ref _isLinkStatisticsChangePending, 0);
                network.Controller.OnLinkStatisticsChanged(args);
            };
            Link = new NodeLinkState(OnLinkChanged);
        }
    }

    /// <summary>The node ID, 1 to 232.</summary>
    public byte Id { get; }

    /// <summary>
    /// What the controller reported about the node during the connect or when it was added. The interview's
    /// <see cref="ZWaveInterviewStage.NodeInfo"/> stage replaces the device classes with those of the node's own node
    /// information frame, and a node restored from the node cache gets those at the connect; neither raises an event of
    /// its own.
    /// </summary>
    public ZWaveProtocolInfo ProtocolInfo => _state.ProtocolInfo;

    public ZWaveNodeStatus Status => _state.Status;

    /// <summary>
    /// The last completed stage of the node's interview; <see cref="ZWaveController.InterviewStageChanged"/> reports each
    /// change. <see cref="ZWaveInterviewStage.ProtocolInfo"/> after the connect, and <see cref="ZWaveInterviewStage.Complete"/>
    /// for the controller's own node.
    /// </summary>
    public ZWaveInterviewStage InterviewStage => _state.InterviewStage;

    /// <summary>
    /// Where the node's interview stands in this connection; <see cref="ZWaveController.InterviewOutcomeChanged"/> reports
    /// each change. <see cref="ZWaveInterviewOutcome.Complete"/> from the connect on for the controller's own node and for a
    /// node restored as complete from the node cache, also while its current values are read.
    /// </summary>
    public ZWaveInterviewOutcome InterviewOutcome => _state.InterviewOutcome;

    /// <summary>The manufacturer ID from the Manufacturer Specific report, or null until the interview read it.</summary>
    public ushort? ManufacturerId => Endpoints[0].GetCapabilityReport<ManufacturerSpecificReport>()?.ManufacturerId;

    /// <summary>The product type from the Manufacturer Specific report, or null until the interview read it.</summary>
    public ushort? ProductType => Endpoints[0].GetCapabilityReport<ManufacturerSpecificReport>()?.ProductTypeId;

    /// <summary>The product ID from the Manufacturer Specific report, or null until the interview read it.</summary>
    public ushort? ProductId => Endpoints[0].GetCapabilityReport<ManufacturerSpecificReport>()?.ProductId;

    /// <summary>
    /// The version of firmware 0 from the Version report, or null until the interview read it and for a node without
    /// Version or that did not answer.
    /// </summary>
    public ZWaveVersion? FirmwareVersion =>
        Endpoints[0].GetCapabilityReport<VersionReport>() is { } report ? new ZWaveVersion(report.Firmware0Version, report.Firmware0SubVersion) : null;

    /// <summary>
    /// Whether the node's lifeline, association group 1 of Multi Channel Association when the root supports it and
    /// otherwise of Association, holds the controller, as a node ID or, in Multi Channel Association, as endpoint 0 of the
    /// controller. Null for a node without either command class, until the interview read the group, when the node did not
    /// answer, and when the group continues in reports that were not read. Follows the report the interview stored: the
    /// one read again after <see cref="ZWaveControllerOptions.ConfigureLifeline"/> added the controller, the cached one for
    /// a node restored from the node cache, and none from the start of <see cref="ReinterviewAsync"/> on.
    /// </summary>
    public bool? IsControllerInLifeline => LifelineInterview.IsControllerInLifeline(Endpoints[0].State, Network.OwnNodeId);

    /// <summary>
    /// The device database's description of the product, found by <see cref="ManufacturerId"/>, <see cref="ProductType"/>,
    /// <see cref="ProductId"/> and <see cref="FirmwareVersion"/> in the interview's
    /// <see cref="ZWaveInterviewStage.DeviceDatabase"/> stage; for the controller's own node, by the controller's
    /// identity at the connect. Null before, and when the database does not know the product or the identity is not known.
    /// </summary>
    public ZWaveDeviceDescription? DeviceDescription => _state.DeviceDescription;

    /// <summary>
    /// The root device at index 0, then the Multi Channel endpoints in ascending index order. Only these endpoints take
    /// requests, see <see cref="ZWaveEndpoint.SendAsync"/>.
    /// </summary>
    public ImmutableArray<ZWaveEndpoint> Endpoints => _state.Endpoints;

    /// <summary>
    /// The link statistics of the current connection: transmissions and received commands counted from the connect on,
    /// the last known signal strength, route and neighbors; <see cref="ZWaveController.LinkStatisticsChanged"/> reports
    /// changes. Null unless <see cref="ZWaveControllerOptions.ReadLinkDiagnostics"/> is set. Each read returns a new
    /// snapshot; read while the dispatch loop changes the statistics, its values may come from consecutive changes.
    /// </summary>
    public ZWaveLinkStatistics? LinkStatistics => Link?.Snapshot;

    /// <summary>
    /// The node sent a command: a report, a notification, a Get or a command that was not decoded, once per command of a
    /// frame, also the reports that answer <see cref="ZWaveEndpoint.GetAsync{TReport}"/>. Raised on the dispatch loop in the
    /// order the commands arrived, before <see cref="ZWaveController.CommandReceived"/>; a handler that throws is logged and
    /// the next handlers still run. A handler must not block, as it delays every other state change and event.
    /// </summary>
    public event EventHandler<ZWaveCommandReceivedEventArgs>? CommandReceived;

    /// <summary>
    /// Sends No Operation once with acknowledgement only, without a route search, and returns whether the node acknowledged
    /// it. The ping does not wait in the node's queue: it is written at once, also while the node is asleep, a command
    /// waits for the node's wake-up or a Get waits for its report. A node that does not acknowledge becomes <see cref="ZWaveNodeStatus.Dead"/>, or
    /// <see cref="ZWaveNodeStatus.Asleep"/> when it can sleep, unless it sent a frame meanwhile. When a listening node
    /// becomes dead, the commands queued for it fail as presumed dead.
    /// </summary>
    /// <exception cref="ZWaveTimeoutException">The controller did not acknowledge, answer or report the transmission in time.</exception>
    /// <exception cref="ZWaveControllerException">The controller rejected the request.</exception>
    /// <exception cref="ZWaveConnectionException">The connection failed.</exception>
    /// <exception cref="ObjectDisposedException">The controller was disposed.</exception>
    /// <exception cref="OperationCanceledException">The <paramref name="cancellationToken"/> was canceled.</exception>
    public Task<bool> PingAsync(CancellationToken cancellationToken = default) => SendQueue.PingAsync(CommandEncoding.PingTransmitOptions, cancellationToken);

    /// <summary>
    /// Interviews the node again from the start. Its interview facts are discarded: the stage goes back to
    /// <see cref="ZWaveInterviewStage.ProtocolInfo"/>, raising <see cref="ZWaveController.InterviewStageChanged"/>, and the
    /// command classes, capability reports, Multi Channel endpoints and <see cref="DeviceDescription"/> are read again; an
    /// endpoint index found again keeps its endpoint object. The node cache keeps the node's previous entry until the new
    /// interview reaches <see cref="ZWaveInterviewStage.Complete"/>, and the current values are read again after it. The
    /// interview follows the scheduling of
    /// <see cref="ZWaveController.StartInterview"/>: a listening node waits for the listening nodes interviewed before it,
    /// and a sleeping node is interviewed at its next wake-up; the interviews of other nodes go on. An interview of this node
    /// that is queued or runs is canceled first, while a reinterview that has not started yet is joined. While a node is
    /// added or removed or the interview of an added node comes first, nothing is discarded.
    /// From the discard on, a request to a Multi Channel endpoint that is not in <see cref="Endpoints"/> throws
    /// <see cref="InvalidOperationException"/> before anything is queued, until the interview finds its index again; a
    /// request queued before is sent as it was encoded. Commands to the root, and to an endpoint found again, are encoded
    /// in the latest version this library has definitions for until the interview read the command class versions again.
    /// </summary>
    /// <param name="cancellationToken">Stops waiting for the interview; the interview goes on.</param>
    /// <returns>
    /// <see cref="ZWaveInterviewOutcome.Complete"/> once the interview is complete, or <see cref="ZWaveInterviewOutcome.GivenUp"/>
    /// once every attempt failed or the interview failed unexpectedly; while the node is dead, the task waits until the
    /// node is alive and its interview ends.
    /// </returns>
    /// <exception cref="InvalidOperationException">
    /// The node is not active (see <see cref="ZWaveControllerOptions.ActiveNodeIds"/>), such as the controller's own node, or
    /// <see cref="ZWaveController.StartInterview"/> was not called.
    /// </exception>
    /// <exception cref="ObjectDisposedException">
    /// The controller was disposed; the task faults with it when the controller is disposed before the interview ended.
    /// </exception>
    /// <exception cref="ZWaveConnectionException">The task faults with it when the connection fails before the interview ended.</exception>
    /// <exception cref="OperationCanceledException">The task faults with it when the <paramref name="cancellationToken"/> was canceled.</exception>
    public Task<ZWaveInterviewOutcome> ReinterviewAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfNotActive();
        var scheduler = Network.Controller.GetInterviewScheduler()
            ?? throw new InvalidOperationException("The interview was not started; call ZWaveController.StartInterview first.");
        return scheduler.ReinterviewAsync(this, cancellationToken);
    }

    /// <summary>
    /// Reads the node's current values again, as the interview does once per connection after it is complete: per endpoint
    /// Basic where it stands for the state, the switch levels, the battery, the sensors, the meters, the sensor alarms and
    /// the notification states, in the types and scales of the capability reports; then, for every endpoint, each supported
    /// thermostat setpoint, humidity setpoint and color component, and the parameterless Gets of every other supported
    /// command class whose reports carry values, where the endpoint's version has them. A supported report of setpoints or
    /// color components that <see cref="ZWaveEndpoint.CapabilityReports"/> lack for an interviewed command class, such as
    /// for a node cached before it was read, is read first and stored there and in the node cache; a node that does not
    /// answer is asked again at the next refresh. The reports reach consumers as <see cref="CommandReceived"/>; a missing
    /// report is ignored.
    /// For a sleeping node the requests wait for its wake-up, and the node is kept awake until they are done. During a
    /// reinterview only what the interview read again is read, so nothing for the root before its node information arrived;
    /// a refresh that was already reading the root when the reinterview started finishes it with the facts it had.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The node is not active (see <see cref="ZWaveControllerOptions.ActiveNodeIds"/>), such as the controller's own node;
    /// or the task faults with it when a reinterview set aside an endpoint whose values were still to be read.
    /// </exception>
    /// <exception cref="ZWaveTransmitException">The task faults with it when the node did not acknowledge a request; the refresh ends there.</exception>
    /// <exception cref="ZWaveTimeoutException">The task faults with it when the controller did not answer in time.</exception>
    /// <exception cref="ZWaveControllerException">The task faults with it when the controller rejected a request.</exception>
    /// <exception cref="ZWaveConnectionException">The task faults with it when the connection failed.</exception>
    /// <exception cref="ObjectDisposedException">The task faults with it when the controller was disposed.</exception>
    /// <exception cref="OperationCanceledException">The task faults with it when the <paramref name="cancellationToken"/> was canceled.</exception>
    public Task RefreshValuesAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfNotActive();
        return new DynamicRefresh(Network, this).RunKeepingAwakeAsync(cancellationToken);
    }

    /// <summary>
    /// Reads the node's route and neighbors from the controller's memory into <see cref="LinkStatistics"/>, after the reads
    /// requested before; nothing is sent to the node, so a sleeping node is read as well. Completes when both reads are done
    /// or skipped, after the <see cref="ZWaveController.LinkStatisticsChanged"/> they raise: a function the controller does
    /// not list, or one that it did not answer in time, refused or answered with something invalid earlier in this
    /// connection, is skipped, and its value stays as it is.
    /// </summary>
    /// <param name="cancellationToken">Stops waiting; the reads still run.</param>
    /// <exception cref="InvalidOperationException">
    /// <see cref="ZWaveControllerOptions.ReadLinkDiagnostics"/> is not set, or the node is the controller's own node. The task
    /// faults with it when the reads of this connection stopped after an unexpected error, which is logged, while the
    /// connection is still up.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The task faults with it when the controller was disposed before the reads ended.</exception>
    /// <exception cref="ZWaveConnectionException">The task faults with it when the connection failed before the reads ended.</exception>
    /// <exception cref="OperationCanceledException">The task faults with it when the <paramref name="cancellationToken"/> was canceled.</exception>
    public Task ReadLinkDiagnosticsAsync(CancellationToken cancellationToken = default)
    {
        var reader = Network.Controller.LinkDiagnostics
            ?? throw new InvalidOperationException("Link diagnostics are not read; set ZWaveControllerOptions.ReadLinkDiagnostics.");
        if (Id == Network.OwnNodeId)
        {
            throw new InvalidOperationException($"Node {Id} is the controller's own node, which has no route or neighbors.");
        }

        return reader.ReadAsync(this, cancellationToken);
    }

    internal ZWaveNetwork Network { get; }

    /// <summary>Whether the node was added to the running connection, which makes it active.</summary>
    internal bool IsAdded { get; init; }

    /// <summary>
    /// Whether an added node may still need the second try of its SUC return route, which only an always listening node
    /// gets. Set before the first try. Cleared when a first try that was not canceled assigned the route or the controller
    /// does not support it, and when the second try ended. A canceled try leaves it set, also when the node still
    /// acknowledges it. Used only by the node's interview runs, of which one runs at a time.
    /// </summary>
    internal bool IsReturnRouteMissing { get; set; }

    /// <summary>The node's requests, written one at a time in their order.</summary>
    internal NodeSendQueue SendQueue { get; }

    /// <summary>Limits the Warnings about this node, such as retries and unknown commands, to one per minute.</summary>
    internal WarningLimiter Warnings { get; }

    /// <summary>The link statistics, changed only on the dispatch loop; null unless <see cref="ZWaveControllerOptions.ReadLinkDiagnostics"/> is set.</summary>
    internal NodeLinkState? Link { get; }

    /// <summary>The current snapshot; replaced only on the dispatch loop.</summary>
    internal NodeState State
    {
        get => _state;
        set => _state = value;
    }

    // On the dispatch loop after each change of Link: queues one raise unless one is queued already, so the changes made
    // before it runs raise one event. Does nothing once the network stopped.
    private void OnLinkChanged()
    {
        if (Interlocked.Exchange(ref _isLinkStatisticsChangePending, 1) == 0)
        {
            Network.TryPost(_raiseLinkStatisticsChanged!);
        }
    }

    private void ThrowIfNotActive()
    {
        if (!Network.IsActive(this))
        {
            throw new InvalidOperationException($"Node {Id} is not active, so the controller sends it nothing on its own.");
        }
    }

    /// <summary>Raises <see cref="CommandReceived"/>; called on the dispatch loop.</summary>
    internal void OnCommandReceived(ZWaveCommandReceivedEventArgs args) => EventInvoker.Raise(CommandReceived, this, args, Network.Logger);
}
