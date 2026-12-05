using System.Collections.Immutable;
using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.Network;

namespace Namotion.ZWave;

/// <summary>
/// The root device (index 0) or a Multi Channel endpoint of a node. The object stays the same while the node is in the
/// network, also when a reinterview sets a Multi Channel endpoint aside and finds its index again; its command class sets
/// are replaced, never changed.
/// </summary>
public sealed class ZWaveEndpoint
{
    private volatile EndpointState _state = EndpointState.Empty;

    internal ZWaveEndpoint(ZWaveNode node, byte index)
    {
        Node = node;
        Index = index;
    }

    public ZWaveNode Node { get; }

    /// <summary>The endpoint index: 0 for the root device, 1 to 127 for a Multi Channel endpoint.</summary>
    public byte Index { get; }

    /// <summary>
    /// The command classes the endpoint supports, with the version the node reported; 0 until the version was queried.
    /// </summary>
    public IReadOnlyDictionary<ZWaveCommandClassId, byte> SupportedCommandClasses => _state.Supported;

    /// <summary>The command classes the endpoint controls, with the version the node reported; 0 until queried.</summary>
    public IReadOnlyDictionary<ZWaveCommandClassId, byte> ControlledCommandClasses => _state.Controlled;

    /// <summary>
    /// The generic device class: the node's protocol info for the root device, the Capability Report for a Multi Channel
    /// endpoint; 0 while the interview did not read it, and for the endpoints of a node with Multi Channel version 1.
    /// </summary>
    public byte GenericDeviceClass => Index == 0 ? Node.ProtocolInfo.GenericDeviceClass : _state.GenericDeviceClass;

    /// <summary>The specific device class, from the same source as <see cref="GenericDeviceClass"/>.</summary>
    public byte SpecificDeviceClass => Index == 0 ? Node.ProtocolInfo.SpecificDeviceClass : _state.SpecificDeviceClass;

    /// <summary>Whether the endpoint supports the command class.</summary>
    public bool Supports(ZWaveCommandClassId commandClass) => _state.Supported.ContainsKey(commandClass);

    /// <summary>
    /// The reports of the endpoint's static interview: on the root the Manufacturer Specific and Version Report, and per
    /// command class its supported report (sensor types and scales, meter scales, notification types and events, binary
    /// sensor and sensor alarm types, multilevel switch type, supported scenes, thermostat and humidity setpoint types,
    /// color components) and the Wake Up interval and capabilities. For Thermostat Setpoint versions 1 and 2 the stored
    /// supported report holds, in interpretation A of its bit mask, the setpoint types the node confirmed. Empty until the
    /// interview read them.
    /// </summary>
    public ImmutableArray<IZWaveCommand> CapabilityReports => _state.CapabilityReports;

    /// <summary>Gets the first capability report of a type that <paramref name="predicate"/> accepts, or null.</summary>
    public TReport? GetCapabilityReport<TReport>(Func<TReport, bool>? predicate = null)
        where TReport : class, IZWaveCommand => _state.GetCapabilityReport(predicate);

    /// <summary>Basic of the endpoint.</summary>
    public BasicApi Basic => field ??= new BasicApi(this);

    /// <summary>Binary Switch of the endpoint.</summary>
    public SwitchBinaryApi SwitchBinary => field ??= new SwitchBinaryApi(this);

    /// <summary>Multilevel Switch of the endpoint.</summary>
    public SwitchMultilevelApi SwitchMultilevel => field ??= new SwitchMultilevelApi(this);

    /// <summary>Manufacturer Specific of the endpoint.</summary>
    public ManufacturerSpecificApi ManufacturerSpecific => field ??= new ManufacturerSpecificApi(this);

    /// <summary>Version of the endpoint.</summary>
    public VersionApi Version => field ??= new VersionApi(this);

    /// <summary>Configuration of the endpoint.</summary>
    public ConfigurationApi Configuration => field ??= new ConfigurationApi(this);

    /// <summary>Wake Up of the endpoint.</summary>
    public WakeUpApi WakeUp => field ??= new WakeUpApi(this);

    /// <summary>Binary Sensor of the endpoint.</summary>
    public SensorBinaryApi SensorBinary => field ??= new SensorBinaryApi(this);

    /// <summary>Multilevel Sensor of the endpoint.</summary>
    public SensorMultilevelApi SensorMultilevel => field ??= new SensorMultilevelApi(this);

    /// <summary>Meter of the endpoint.</summary>
    public MeterApi Meter => field ??= new MeterApi(this);

    /// <summary>Notification of the endpoint.</summary>
    public NotificationApi Notification => field ??= new NotificationApi(this);

    /// <summary>Sensor Alarm of the endpoint.</summary>
    public SensorAlarmApi SensorAlarm => field ??= new SensorAlarmApi(this);

    /// <summary>Battery of the endpoint.</summary>
    public BatteryApi Battery => field ??= new BatteryApi(this);

    /// <summary>Central Scene of the endpoint.</summary>
    public CentralSceneApi CentralScene => field ??= new CentralSceneApi(this);

    /// <summary>
    /// Sends a command to the endpoint in the version the endpoint reported for its command class (while that is not known,
    /// the latest version this library has definitions for, see <see cref="ZWaveCommandClassApi"/>) and completes when the
    /// node acknowledged it. A Multi Channel endpoint takes requests only while it is in <see cref="ZWaveNode.Endpoints"/>;
    /// a request queued before is sent as it was encoded, also when a reinterview set the endpoint aside meanwhile. The
    /// commands of one node are written in the order they were sent; a node that does not acknowledge gets up to
    /// <see cref="ZWaveControllerOptions.SendDataAttempts"/> attempts. A command to a node that can sleep waits while the
    /// node is asleep, and when the node does not acknowledge it, the node is asleep and the command waits for its next
    /// wake-up without counting the attempt; only <paramref name="cancellationToken"/> bounds that wait. Canceling a
    /// command that is still queued removes it; once written, the controller finishes it.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="command"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The command needs a later command class version than the endpoint supports, or a value does not fit its field; thrown before anything is queued.</exception>
    /// <exception cref="InvalidOperationException">The endpoint is not in <see cref="ZWaveNode.Endpoints"/>, as a reinterview set it aside until the interview finds it again or the node no longer has it; or the command's parameters are inconsistent, see <see cref="IZWaveCommand.EncodePayload"/>; thrown before anything is queued.</exception>
    /// <exception cref="ZWaveTransmitException">The node acknowledged no attempt, or the controller reported another transmission failure for the last attempt; or a listening node acknowledged no attempt of an earlier command or ping, so it is presumed dead and this one was not sent.</exception>
    /// <exception cref="ZWaveTimeoutException">The controller did not acknowledge, answer or report the transmission in time.</exception>
    /// <exception cref="ZWaveControllerException">The controller rejected the request.</exception>
    /// <exception cref="ZWaveConnectionException">The connection failed.</exception>
    /// <exception cref="ObjectDisposedException">The controller was disposed.</exception>
    /// <exception cref="OperationCanceledException">The <paramref name="cancellationToken"/> was canceled.</exception>
    public Task SendAsync(IZWaveCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        return Node.SendQueue.SendAsync(CommandEncoding.Encode(this, command), cancellationToken);
    }

    /// <summary>
    /// Sends a Get like <see cref="SendAsync"/> and returns the endpoint's report: the next <typeparamref name="TReport"/>
    /// from this node and endpoint that <paramref name="predicate"/> accepts, within
    /// <see cref="ZWaveControllerOptions.ReportTimeout"/> after the node acknowledged the Get. The node's next command is
    /// written only after the report or the timeout. The report is raised as <see cref="ZWaveNode.CommandReceived"/> too. A Get
    /// to a node that is asleep waits for its wake-up like <see cref="SendAsync"/>. The Get waits for its report from when it is
    /// queued for writing to the controller, also during the retry delay of a jammed transmission, so that a report before the
    /// transmit report counts; a report the node sends on its own meanwhile answers it too.
    /// </summary>
    /// <remarks>Pass a <paramref name="predicate"/> when several reports can match, such as reports of different sensor types. The predicate runs on the dispatch loop, so it must not block; when it throws, the Get fails with its exception, also when the transmission fails afterwards.</remarks>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The Get needs a later command class version than the endpoint supports, or a value does not fit its field; thrown before anything is queued.</exception>
    /// <exception cref="InvalidOperationException">The endpoint is not in <see cref="ZWaveNode.Endpoints"/>, as a reinterview set it aside until the interview finds it again or the node no longer has it; or the Get's parameters are inconsistent, see <see cref="IZWaveCommand.EncodePayload"/>; thrown before anything is queued.</exception>
    /// <exception cref="ZWaveTimeoutException">No matching report arrived in time, or the controller did not acknowledge, answer or report the transmission in time.</exception>
    /// <exception cref="ZWaveTransmitException">The node acknowledged no attempt, or the controller reported another transmission failure for the last attempt; or a listening node acknowledged no attempt of an earlier command or ping, so it is presumed dead and this one was not sent.</exception>
    /// <exception cref="ZWaveControllerException">The controller rejected the request.</exception>
    /// <exception cref="ZWaveConnectionException">The connection failed.</exception>
    /// <exception cref="ObjectDisposedException">The controller was disposed.</exception>
    /// <exception cref="OperationCanceledException">The <paramref name="cancellationToken"/> was canceled.</exception>
    public Task<TReport> GetAsync<TReport>(IZWaveCommand request, Func<TReport, bool>? predicate = null, CancellationToken cancellationToken = default)
        where TReport : class, IZWaveCommand<TReport>
    {
        ArgumentNullException.ThrowIfNull(request);
        return GetCoreAsync<TReport>(Node.SendQueue.GetAsync(this, request, predicate, returnsNullOnTimeout: false, cancellationToken));
    }

    /// <summary>
    /// Sends a Get like <see cref="GetAsync{TReport}"/> and returns its report, or null when no report that
    /// <paramref name="predicate"/> accepts arrived within <see cref="ZWaveControllerOptions.ReportTimeout"/>.
    /// </summary>
    /// <exception cref="ZWaveTimeoutException">The controller did not answer in time.</exception>
    /// <exception cref="ZWaveTransmitException">The node did not acknowledge the Get.</exception>
    /// <exception cref="ZWaveControllerException">The controller rejected the request.</exception>
    /// <exception cref="ZWaveConnectionException">The connection failed.</exception>
    /// <exception cref="ObjectDisposedException">The network was disposed.</exception>
    /// <exception cref="OperationCanceledException">The <paramref name="cancellationToken"/> was canceled.</exception>
    internal async Task<TReport?> GetOrNullAsync<TReport>(IZWaveCommand request, Func<TReport, bool>? predicate, CancellationToken cancellationToken)
        where TReport : class, IZWaveCommand<TReport> =>
        (TReport?)await Node.SendQueue.GetAsync(this, request, predicate, returnsNullOnTimeout: true, cancellationToken).ConfigureAwait(false);

    // Without returnsNullOnTimeout the queue completes a Get with its report or fails it.
    private static async Task<TReport> GetCoreAsync<TReport>(Task<IZWaveCommand?> get)
        where TReport : class, IZWaveCommand<TReport> =>
        (TReport)(await get.ConfigureAwait(false))!;

    /// <summary>The current snapshot; replaced only on the dispatch loop.</summary>
    internal EndpointState State
    {
        get => _state;
        set => _state = value;
    }
}
