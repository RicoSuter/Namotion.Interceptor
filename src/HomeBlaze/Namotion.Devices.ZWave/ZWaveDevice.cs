using System.ComponentModel;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.Abstractions.Devices;
using HomeBlaze.Abstractions.Networking;
using Microsoft.Extensions.Logging;
using Namotion.Devices.ZWave.Mapping;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry.Attributes;
using Namotion.ZWave;
using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.DeviceDatabase;
using Namotion.ZWave.Diagnostics;

namespace Namotion.Devices.ZWave;

/// <summary>
/// A node of a Z-Wave network, with one child subject per capability. Its readings keep their last value across a
/// reconnect of the stick and are read again by the refresh of the current values; <see cref="IsConnected"/> is false
/// while the stick is disconnected, for a dead or unknown node and for a sleeping node that was never heard from. A device
/// the hub removed, as its node was hidden or left the network or as the stick now belongs to another network, is never
/// used again: it is not connected, and its requests and those of its components fail.
/// </summary>
[InterceptorSubject]
[System.Diagnostics.CodeAnalysis.SuppressMessage("SonarAnalyzer", "S1200", Justification = "A device root aggregates its function subjects and the capability interfaces it implements; splitting it would only spread the same dependencies across files.")]
public partial class ZWaveDevice : IDeviceInfo, ISoftwareState, IConnectionState, ILastUpdatedProvider, ITitleProvider, IIconProvider, IDisposable
{
    /// <summary>How long a request to a node that can sleep waits for its wake-up.</summary>
    public static readonly TimeSpan WakeUpTimeout = TimeSpan.FromMinutes(10);

    private readonly ZWaveHub _hub;

    // Written under the hub's dispatch lock, by a handler or by the bind of a new connection. Operations read it from
    // other threads, so it is a volatile bool that is true only while the lifeline is known to contain the controller.
    private volatile bool _isControllerInLifeline;

    // Written and read only under the hub's dispatch lock, by a handler or by the bind of a new connection.
    private ZWaveNodeFacts _facts = ZWaveNodeFacts.Empty;
    private ZWaveComponentPlan? _plan;
    private byte? _lastSceneSequenceNumber;

    // The node whose statistics Link took last, so that its counts after the last handled event reach the totals. Cleared
    // once the connection does not read link diagnostics, so that it does not keep its disposed controller alive.
    private ZWaveNode? _linkNode;

    internal ZWaveDevice(ZWaveHub hub, byte nodeId)
    {
        _hub = hub;
        NodeId = nodeId;
        ConfigurationVersion = hub.GetDeviceConfigurationVersion(nodeId);

        Status = null;
        InterviewStage = null;
        InterviewOutcome = null;
        IsLifelineMissing = null;
        IsBeingSetUp = false;
        HasCompletedInterview = false;
        HasCommunicated = false;
        ProtocolInfo = null;
        ManufacturerId = null;
        ProductType = null;
        ProductId = null;
        FirmwareVersion = null;
        DeviceDescription = null;
        LastUpdated = null;
        Link = null;

        Battery = null;
        Tamper = null;
        Switches = [];
        Dimmers = [];
        RollerShutters = [];
        Meters = [];
        TemperatureSensors = [];
        HumiditySensors = [];
        LightSensors = [];
        RainSensors = [];
        CarbonDioxideSensors = [];
        DoorSensors = [];
        PresenceSensors = [];
        WaterLeakSensors = [];
        SmokeSensors = [];
        CarbonMonoxideSensors = [];
        Buttons = [];
        Notifications = [];
        Values = [];
    }

    /// <summary>Gets the node ID.</summary>
    [State(Position = 1)]
    public int NodeId { get; }

    /// <summary>Gets the node's status, null before the first connect.</summary>
    [State(Position = 410, IsDiscrete = true)]
    [Category("Network")]
    public partial ZWaveNodeStatus? Status { get; internal set; }

    /// <summary>Gets the last completed interview stage.</summary>
    [State(Position = 411, IsDiscrete = true)]
    [Category("Network")]
    public partial ZWaveInterviewStage? InterviewStage { get; internal set; }

    /// <summary>Gets where the interview stands: not started, in progress, waiting for the node, complete or given up.</summary>
    [State(Position = 412, IsDiscrete = true)]
    [Category("Network")]
    public partial ZWaveInterviewOutcome? InterviewOutcome { get; internal set; }

    /// <summary>
    /// Gets whether the node's lifeline (association group 1) misses the controller, so that the node sends no
    /// unsolicited reports; null when it is unknown.
    /// </summary>
    [State(Position = 413, IsDiscrete = true)]
    [Category("Network")]
    public partial bool? IsLifelineMissing { get; internal set; }

    /// <summary>
    /// Gets what the user must do so that the device can be read, or null: it fell asleep during its setup, or, while the
    /// stick is connected, it was never completely read and is asleep, does not answer or its interview was given up. A
    /// device that has its components shows nothing while it is interviewed again.
    /// </summary>
    [Derived]
    [State(Position = 414)]
    [Category("Network")]
    public string? InterviewMessage => (InterviewOutcome, Status) switch
    {
        (ZWaveInterviewOutcome.WaitingForNode, ZWaveNodeStatus.Asleep) when IsBeingSetUp =>
            $"Device {NodeId} fell asleep during setup. Wake it, usually by pressing its button.",
        _ when HasCompletedInterview || !IsHubConnected => null,
        (ZWaveInterviewOutcome.WaitingForNode, ZWaveNodeStatus.Asleep) when ManufacturerId is null =>
            "HomeBlaze does not know this device yet, because it is asleep. Wake it, usually by pressing its button. Otherwise it is usually read the next time it wakes up by itself.",
        (ZWaveInterviewOutcome.WaitingForNode, ZWaveNodeStatus.Asleep) =>
            "This device is not completely read yet, because it is asleep. Wake it, usually by pressing its button. Otherwise it is usually read the next time it wakes up by itself.",
        (ZWaveInterviewOutcome.WaitingForNode, ZWaveNodeStatus.Dead) => "This device does not answer. Check that it has power and is in range.",
        (ZWaveInterviewOutcome.GivenUp, _) => "HomeBlaze could not read this device after several attempts. Use Interview Again, and wake the device if it runs on a battery.",
        _ => null
    };

    /// <summary>Gets the device database's description of the product, or null when the database does not know it.</summary>
    public partial ZWaveDeviceDescription? DeviceDescription { get; internal set; }

    /// <inheritdoc />
    [State(Position = 950)]
    public partial DateTimeOffset? LastUpdated { get; internal set; }

    /// <summary>Gets the link to the node: transmission counts, signal strength, route and neighbors; null while the hub does not read link diagnostics.</summary>
    [State]
    public partial ZWaveLinkDiagnostics? Link { get; internal set; }

    /// <summary>Gets or sets whether the device was added while the hub was connected and its first interview is not complete.</summary>
    internal partial bool IsBeingSetUp { get; set; }

    /// <summary>
    /// Gets or sets whether an interview of the node completed once, so that the device has its components. The
    /// <see cref="InterviewStage"/> does not say so, as a reinterview lowers it, nor does the identity, which the saved data
    /// of an interrupted interview already has.
    /// </summary>
    internal partial bool HasCompletedInterview { get; set; }

    /// <summary>
    /// Gets or sets whether the node was ever heard from, now or according to the saved interview data. A node that can sleep
    /// is assumed to be asleep at the connect, so its <see cref="Status"/> does not say so.
    /// </summary>
    internal partial bool HasCommunicated { get; set; }

    internal partial ZWaveProtocolInfo? ProtocolInfo { get; set; }

    internal partial ushort? ManufacturerId { get; set; }

    internal partial ushort? ProductType { get; set; }

    internal partial ushort? ProductId { get; set; }

    internal partial string? FirmwareVersion { get; set; }

    /// <summary>Gets the basic device class, such as <c>0x04</c>.</summary>
    [Derived]
    [State(Position = 420)]
    [Category("Device")]
    public string? BasicDeviceClass => FormatDeviceClass(ProtocolInfo?.BasicDeviceClass);

    /// <summary>Gets the generic device class, such as <c>0x10</c> for a binary switch.</summary>
    [Derived]
    [State(Position = 421)]
    [Category("Device")]
    public string? GenericDeviceClass => FormatDeviceClass(ProtocolInfo?.GenericDeviceClass);

    /// <summary>Gets the specific device class.</summary>
    [Derived]
    [State(Position = 422)]
    [Category("Device")]
    public string? SpecificDeviceClass => FormatDeviceClass(ProtocolInfo?.SpecificDeviceClass);

    /// <summary>Gets whether the node is always listening, so that it never sleeps.</summary>
    [Derived]
    [State(Position = 423)]
    [Category("Device")]
    public bool? IsListening => ProtocolInfo?.IsListening;

    /// <inheritdoc />
    [Derived]
    public string? Manufacturer => DeviceDescription?.Manufacturer ?? (ManufacturerId is { } manufacturerId ? ZWaveDeviceDatabase.GetManufacturerName(manufacturerId) : null);

    /// <inheritdoc />
    [Derived]
    public string? Model => DeviceDescription?.Label;

    /// <inheritdoc />
    [Derived]
    public string? ProductCode => ManufacturerId is { } manufacturerId && ProductType is { } productType && ProductId is { } productId
        ? ZWaveFormatting.FormatProductCode(manufacturerId, productType, productId)
        : null;

    /// <inheritdoc />
    public string? SerialNumber => null;

    /// <inheritdoc />
    public string? HardwareRevision => null;

    /// <inheritdoc />
    [Derived]
    public string? SoftwareVersion => FirmwareVersion;

    /// <inheritdoc />
    public string? AvailableSoftwareUpdate => null;

    /// <inheritdoc />
    [Derived]
    public bool IsConnected => IsHubConnected && (Status is ZWaveNodeStatus.Alive or ZWaveNodeStatus.Awake || (Status == ZWaveNodeStatus.Asleep && HasCommunicated));

    /// <inheritdoc />
    [Derived]
    public string? Title => Configuration?.Name ?? (Model is { } model ? $"{model} ({NodeId})" : $"Node {NodeId}");

    /// <inheritdoc />
    [Derived]
    public string IconName => IsConnected ? "Sensors" : "SensorsOff";

    /// <inheritdoc />
    [Derived]
    public string? IconColor
    {
        get
        {
            if (Status == ZWaveNodeStatus.Dead)
            {
                return "Error";
            }

            if (IsConnected)
            {
                return "Success";
            }

            // Without a color, a device that is not connected shows as an error, which a sleeping one is not.
            return IsHubConnected && Status == ZWaveNodeStatus.Asleep ? "Default" : null;
        }
    }

    /// <summary>Gets the configuration of the device in its hub, or null when it has none, the hub removed the device or the stick belongs to another network than the configured one.</summary>
    public ZWaveDeviceConfiguration? Configuration => IsInHub ? _hub.GetDeviceConfiguration(NodeId) : null;

    [Derived]
    [PropertyAttribute("Ping", KnownAttributes.IsEnabled)]
    public bool Ping_IsEnabled => IsHubConnected;

    [Derived]
    [PropertyAttribute("Refresh", KnownAttributes.IsEnabled)]
    public bool Refresh_IsEnabled => IsHubConnected && InterviewOutcome == ZWaveInterviewOutcome.Complete;

    [Derived]
    [PropertyAttribute("Reinterview", KnownAttributes.IsEnabled)]
    public bool Reinterview_IsEnabled => IsHubConnected;

    [Derived]
    [PropertyAttribute("SetConfigurationParameter", KnownAttributes.IsEnabled)]
    public bool SetConfigurationParameter_IsEnabled => IsHubConnected;

    [Derived]
    [PropertyAttribute("RemoveFailedDevice", KnownAttributes.IsEnabled)]
    public bool RemoveFailedDevice_IsEnabled => IsInHub && _hub.CanRemoveFailedDevice && Status is ZWaveNodeStatus.Dead or ZWaveNodeStatus.Asleep;

    [Derived]
    [PropertyAttribute("ReadLinkDiagnostics", KnownAttributes.IsEnabled)]
    public bool ReadLinkDiagnostics_IsEnabled => IsHubConnected && Link is not null;

    internal ZWaveHub Hub => _hub;

    /// <summary>
    /// Gets the version of the configuration of the node ID when the device was created, so that a save that started before
    /// the hub removed the device does not change the configuration of the next one with the node ID.
    /// </summary>
    internal long ConfigurationVersion { get; }

    /// <summary>
    /// Gets whether the hub still has this device. A removed device never returns: its node ID may name another node, whose
    /// device is another instance.
    /// </summary>
    private bool IsInHub => _hub.Devices.TryGetValue(NodeId, out var device) && ReferenceEquals(device, this);

    private bool IsHubConnected => _hub.IsConnected && IsInHub;

    /// <summary>Sends No Operation to the node once and returns whether it acknowledged it; also while the node sleeps.</summary>
    /// <exception cref="InvalidOperationException">The device is no longer part of the hub, or the stick is not connected.</exception>
    /// <exception cref="ObjectDisposedException">The hub closed the connection while the request ran, as it reconnected or stopped.</exception>
    /// <exception cref="ZWaveException">The request failed in the SDK: <see cref="ZWaveConnectionException"/>, <see cref="ZWaveTransmitException"/> or <see cref="ZWaveTimeoutException"/>.</exception>
    [Operation(Title = "Ping", Description = "Sends a No Operation frame to the device and returns whether it acknowledged it.", Icon = "NetworkPing", Position = 1)]
    public async Task<bool> PingAsync(CancellationToken cancellationToken) => await GetNode().PingAsync(cancellationToken);

    /// <summary>Reads the current values again; a sleeping node answers at its next wake-up, at most <see cref="WakeUpTimeout"/> later.</summary>
    /// <exception cref="InvalidOperationException">The device is no longer part of the hub, the stick is not connected, the node's interview has not completed, so the values to read are not known, or the node is presumed dead.</exception>
    /// <exception cref="ObjectDisposedException">The hub closed the connection while the request ran, as it reconnected or stopped.</exception>
    /// <exception cref="TimeoutException">A sleeping node did not wake up within <see cref="WakeUpTimeout"/>.</exception>
    /// <exception cref="ZWaveException">The request failed in the SDK: <see cref="ZWaveConnectionException"/>, <see cref="ZWaveTransmitException"/> or <see cref="ZWaveTimeoutException"/>.</exception>
    [Operation(Title = "Refresh", Description = "Reads the current values of the device again. A sleeping device answers at its next wake-up.", Icon = "Refresh", Position = 2)]
    public async Task RefreshAsync(CancellationToken cancellationToken)
    {
        var node = GetNode();
        if (node.InterviewOutcome != ZWaveInterviewOutcome.Complete)
        {
            throw new InvalidOperationException($"The interview of node {NodeId} has not completed, so the values to read are not known yet.");
        }

        await RunAsync(node, static (refreshed, token) => refreshed.RefreshValuesAsync(token), cancellationToken);
    }

    /// <summary>
    /// Starts interviewing the node again and returns once the SDK accepted it, without waiting for the interview, which
    /// for a dead or sleeping node lasts until the node is reachable. <see cref="InterviewStage"/> and
    /// <see cref="InterviewOutcome"/> show its progress, and the components are reconciled once it is complete.
    /// </summary>
    /// <exception cref="InvalidOperationException">The device is no longer part of the hub, or the stick is not connected.</exception>
    /// <exception cref="ZWaveConnectionException">The connection failed before the SDK accepted the interview.</exception>
    /// <exception cref="ObjectDisposedException">The hub closed the connection before the SDK accepted the interview, as it reconnected or stopped.</exception>
    [Operation(Title = "Interview Again", Description = "Starts interviewing the device again, for example after a firmware update. A sleeping device is interviewed at its next wake-up.", Icon = "Replay", Position = 3)]
    public async Task ReinterviewAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var interview = GetNode().ReinterviewAsync(CancellationToken.None);
        if (interview.IsCompleted)
        {
            // Not accepted, such as when the controller is closing.
            await interview;
            return;
        }

        _ = LogInterviewOutcomeAsync(interview);
    }

    /// <summary>Sets a configuration parameter of the root device to a signed value of 1, 2 or 4 bytes.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The number is outside 0 to 255, the size is not 1, 2 or 4, or the value does not fit the size.</exception>
    /// <exception cref="InvalidOperationException">The device is no longer part of the hub, the stick is not connected, or the node is presumed dead.</exception>
    /// <exception cref="ObjectDisposedException">The hub closed the connection while the request ran, as it reconnected or stopped.</exception>
    /// <exception cref="TimeoutException">A sleeping node did not wake up within <see cref="WakeUpTimeout"/>.</exception>
    /// <exception cref="ZWaveException">The request failed in the SDK: <see cref="ZWaveConnectionException"/>, <see cref="ZWaveTransmitException"/> or <see cref="ZWaveTimeoutException"/>.</exception>
    [Operation(Title = "Set Configuration Parameter", Description = "Sets a configuration parameter of the device, as its manual describes, to a signed value of 1, 2 or 4 bytes.", Icon = "Tune", Position = 4, RequiresConfirmation = true)]
    public Task SetConfigurationParameterAsync(int number, int value, int size, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(number, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(number, byte.MaxValue);
        if (size is not (1 or 2 or 4))
        {
            throw new ArgumentOutOfRangeException(nameof(size), size, "The size must be 1, 2 or 4 bytes.");
        }

        // Created before the endpoint is resolved, so that a value that does not fit throws also while not connected.
        var command = ConfigurationSet.Create((byte)number, value, (byte)size);
        return SendAsync(0, (endpoint, token) => endpoint.SendAsync(command, token), readBack: null, cancellationToken);
    }

    /// <summary>
    /// Removes the device from the stick when it is lost or broken, and returns once the stick accepted the removal: it must
    /// be dead or asleep, not answer a ping and be on the stick's failed list. The rest runs in the hub, which shows the
    /// result in <see cref="ZWaveHub.LastOperationResult"/> and reconnects.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The device is no longer part of the hub, neither dead nor asleep, answered or is not on the failed list, or the
    /// hub can't start it, see <see cref="ZWaveHub.OperationBlockedReason"/>.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The hub closed the connection while it started, as it stopped.</exception>
    /// <exception cref="ZWaveException">
    /// The stick refused the removal or a check failed in the SDK. With <see cref="ZWaveNetworkOperationException"/>, the
    /// removal may still run, and the hub shows its result.
    /// </exception>
    [Operation(Title = "Remove Failed Device", Description = ZWaveHubOperationText.RemoveFailedDescription, Icon = "DeleteForever", Position = 5, RequiresConfirmation = true)]
    public async Task RemoveFailedDeviceAsync(CancellationToken cancellationToken)
    {
        // Only this controller is used from here on, so that the number can't mean another device.
        var (controller, node) = GetControllerAndNode();
        if (node.Status is not (ZWaveNodeStatus.Dead or ZWaveNodeStatus.Asleep))
        {
            throw new InvalidOperationException($"Device {NodeId} is neither dead nor asleep, so it can't be removed as a failed device.");
        }

        await _hub.Operations.StartRemovingFailedAsync(controller, node.Id, cancellationToken);
    }

    /// <summary>
    /// Reads the node's route and neighbors from the stick's memory into <see cref="Link"/>, without sending anything to
    /// the node, so a sleeping node is read as well. Returns when the reads are done, with true when at least one of them
    /// was read and false when the stick provides neither, as it does not list the function or stopped answering it in
    /// this connection; <see cref="Link"/> shows them right after.
    /// </summary>
    /// <exception cref="InvalidOperationException">The device is no longer part of the hub, the stick is not connected, the device has no link because the connection does not read link diagnostics, or the reads of this connection stopped after an unexpected error, which is logged.</exception>
    /// <exception cref="ObjectDisposedException">The hub closed the connection while the reads ran, as it reconnected or stopped.</exception>
    /// <exception cref="ZWaveConnectionException">The connection failed while the reads ran.</exception>
    [Operation(Title = "Read Link Diagnostics", Icon = "Route", Position = 6, Description = "Reads the route and the neighbors of the device from the stick's memory, without sending anything to the device. The result is False when the stick provides neither.")]
    public async Task<bool> ReadLinkDiagnosticsAsync(CancellationToken cancellationToken)
    {
        var node = GetNode();
        if (Link is null)
        {
            throw new InvalidOperationException("The hub does not read link diagnostics.");
        }

        return await node.ReadLinkDiagnosticsAsync(cancellationToken);
    }

    /// <summary>
    /// Sets the name and whether the device is hidden, writes the hub's configuration and applies it: a name applies at
    /// once, hiding or showing the device reconnects the hub.
    /// </summary>
    /// <returns>Whether the configuration was written; false when no configuration writer stored it.</returns>
    /// <exception cref="InvalidOperationException">The device is no longer part of the hub, or the stick belongs to another network than the configured one, whose configuration this device does not belong to.</exception>
    public Task<bool> UpdateConfigurationAsync(string? name, bool isHidden, CancellationToken cancellationToken) =>
        _hub.UpdateDeviceConfigurationAsync(this, new ZWaveDeviceConfiguration
        {
            Name = string.IsNullOrWhiteSpace(name) ? null : name.Trim(),
            IsHidden = isHidden
        }, cancellationToken);

    /// <inheritdoc />
    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Binds the device to the node of a new connection, and reconciles its components when the node is complete. A device
    /// that was complete before keeps its identity, facts and components until the node completes its interview again.
    /// </summary>
    internal void Bind(ZWaveNode node)
    {
        _lastSceneSequenceNumber = null;
        BindLink(node);
        if (node.InterviewOutcome == ZWaveInterviewOutcome.Complete)
        {
            Complete(node);
        }
        else if (_plan is null)
        {
            Update(node);
        }
        else
        {
            RefreshState(node);
        }
    }

    /// <summary>Takes the full state of a node whose interview completed, and reconciles the components.</summary>
    internal void Complete(ZWaveNode node)
    {
        IsBeingSetUp = false;
        Update(node);
        ReconcileComponents();
    }

    /// <summary>Refreshes the status, stage and outcome, on every event of the node.</summary>
    internal void RefreshState(ZWaveNode node)
    {
        if (node.Status is ZWaveNodeStatus.Alive or ZWaveNodeStatus.Awake || node.InterviewStage > ZWaveInterviewStage.ProtocolInfo)
        {
            _hub.TryRun(() => HasCommunicated = true);
        }

        // They change at each connect, so that an observer that always throws would otherwise end one attempt per change.
        _hub.TryRun(() => Status = node.Status);
        _hub.TryRun(() => InterviewStage = node.InterviewStage);
        _hub.TryRun(() => InterviewOutcome = node.InterviewOutcome);
    }

    internal void ApplyFacts(ZWaveNodeFacts facts) => _facts = facts;

    /// <summary>Takes whether the node's lifeline contains the controller, null when it is unknown.</summary>
    internal void ApplyLifeline(bool? isControllerInLifeline)
    {
        _isControllerInLifeline = isControllerInLifeline == true;
        IsLifelineMissing = isControllerInLifeline is { } isInLifeline ? !isInLifeline : null;
    }

    // The statistics are null exactly when the connection does not read link diagnostics; a link created again starts its
    // totals at 0. Each step runs in its own TryRun, so that an observer that throws cannot stop the bind. The previous
    // node's snapshot stays readable after its controller was disposed.
    private void BindLink(ZWaveNode node)
    {
        if (node.LinkStatistics is { } current)
        {
            var link = Link ?? new ZWaveLinkDiagnostics(_hub);
            var previous = _linkNode;
            _linkNode = node;
            if (ReferenceEquals(previous, node))
            {
                // The same connection: binding it again would add its counts to the totals twice.
                _hub.TryRun(() => link.Apply(current));
            }
            else
            {
                if (previous?.LinkStatistics is { } final)
                {
                    _hub.TryRun(() => link.Apply(final));
                }

                _hub.TryRun(() => link.Bind(current));
            }

            _hub.TryRun(() => Link = link);
        }
        else
        {
            _linkNode = null;
            _hub.TryRun(() => Link = null);
        }
    }

    // Identity and facts are taken only at bind and at Complete: a re-interview clears the root's state meanwhile, and
    // routing, read-back and the title keep working on the facts of the last complete interview.
    private void Update(ZWaveNode node)
    {
        RefreshState(node);
        ProtocolInfo = node.ProtocolInfo;
        ManufacturerId = node.ManufacturerId;
        ProductType = node.ProductType;
        ProductId = node.ProductId;
        FirmwareVersion = node.FirmwareVersion?.ToString();
        DeviceDescription = node.DeviceDescription;
        ApplyFacts(ZWaveNodeFacts.From(node));
        ApplyLifeline(node.IsControllerInLifeline);
    }

    /// <summary>Disposes the components, which stops the timers of the button and tamper components.</summary>
    protected virtual void Dispose(bool disposing)
    {
        if (!disposing)
        {
            return;
        }

        foreach (var component in GetComponents())
        {
            component.Dispose();
        }
    }

    // Observes the interview task, which faults when the connection ends first, so that it is never unobserved.
    private async Task LogInterviewOutcomeAsync(Task<ZWaveInterviewOutcome> interview)
    {
        try
        {
            var outcome = await interview.ConfigureAwait(false);
            _hub.Logger.LogInformation("The interview of node {NodeId} that was started again ended: {Outcome}.", NodeId, outcome);
        }
        catch (Exception exception)
        {
            _hub.Logger.LogInformation(exception, "The interview of node {NodeId} that was started again ended without an outcome.", NodeId);
        }
    }

    private static string? FormatDeviceClass(byte? deviceClass) => deviceClass is { } value ? $"0x{value:X2}" : null;
}
