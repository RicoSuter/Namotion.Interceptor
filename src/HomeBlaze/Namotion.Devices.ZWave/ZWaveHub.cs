using System.ComponentModel;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.Abstractions.Devices;
using HomeBlaze.Abstractions.Networking;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Attributes;
using Namotion.ZWave;
using Namotion.ZWave.Transport;

namespace Namotion.Devices.ZWave;

/// <summary>
/// A Z-Wave network on a USB stick or a network bridge (such as ser2net), with a <see cref="ZWaveDevice"/> per node except
/// the controller's own node and the hidden ones. It reconnects with a backoff after a connection failure and keeps the
/// device and component subjects across reconnects to the same network, but replaces them for a stick with another home
/// ID; the static facts of the nodes are kept in a node cache in
/// <c>ZWave/NodeCache</c> of the data directory, so that a restart needs no interview.
/// </summary>
[Category("Hardware")]
[Description("Z-Wave network of a USB stick or a network bridge, with a subject for each device")]
[DisplayName("Z-Wave hub")]
[SubjectIcon("Hub")]
[InterceptorSubject]
public partial class ZWaveHub : BackgroundService, IConfigurable, IMonitoredService, IHubDevice, IConnectionState, IDeviceInfo, ISoftwareState, ITitleProvider, IIconProvider
{
    private readonly ILogger<ZWaveHub> _logger;
    private readonly ILoggerFactory _loggerFactory;

    public ZWaveHub(ILogger<ZWaveHub> logger, ILoggerFactory loggerFactory)
    {
        _logger = logger;
        _loggerFactory = loggerFactory;
        Operations = new ZWaveHubOperations(this, _attemptLock);

        PortName = null;
        Host = null;
        Port = 0;
        SetWakeUpDestination = true;
        ConfigureLifeline = true;
        ReadLinkDiagnostics = true;
        HomeId = null;
        DeviceConfigurations = [];

        IsConnected = false;
        Status = ServiceStatus.Stopped;
        StatusMessage = null;
        ConnectedHomeId = null;
        OwnNodeId = null;
        Manufacturer = null;
        Model = null;
        ProductCode = null;
        SoftwareVersion = null;
        LibraryVersion = null;
        NetworkNodeIds = [];
        Devices = [];

        IsPairing = null;
        CurrentOperation = ZWaveHubOperationKind.None;
        OperationStep = null;
        OperationDeadline = null;
        LastOperationResult = null;
        LastOperationTime = null;
        OperationController = null;
        NetworkManagementState = null;
        IsReconnectPending = false;
        IsRestartingPairing = false;
        MayStillRemoveDevice = false;
    }

    /// <summary>Gets or sets the serial port of the stick; on Linux a <c>/dev/serial/by-id/...</c> path, which survives replugging.</summary>
    [Configuration]
    public partial string? PortName { get; set; }

    /// <summary>Gets or sets the host of a network bridge (such as ser2net) instead of a serial port.</summary>
    [Configuration]
    public partial string? Host { get; set; }

    /// <summary>Gets or sets the TCP port of the network bridge.</summary>
    [Configuration]
    public partial int Port { get; set; }

    /// <summary>Gets or sets whether the interview makes the controller the wake-up destination of sleeping nodes (default true).</summary>
    [Configuration]
    public partial bool SetWakeUpDestination { get; set; }

    /// <summary>Gets or sets whether the interview adds the controller to a lifeline that misses it (default true).</summary>
    [Configuration]
    public partial bool ConfigureLifeline { get; set; }

    /// <summary>
    /// Gets or sets whether the devices show their link: transmission counts, routes and neighbors, read from the stick
    /// without radio traffic (default true).
    /// </summary>
    [Configuration]
    public partial bool ReadLinkDiagnostics { get; set; }

    /// <summary>Gets or sets the home ID of the network the device configurations belong to; set from the stick at the first connect.</summary>
    [Configuration]
    public partial uint? HomeId { get; set; }

    /// <summary>Gets or sets the configuration per node ID: name and whether the device is hidden.</summary>
    [Configuration]
    public partial Dictionary<int, ZWaveDeviceConfiguration> DeviceConfigurations { get; set; }

    /// <inheritdoc />
    [State(IsDiscrete = true)]
    public partial bool IsConnected { get; internal set; }

    /// <inheritdoc />
    [State(IsDiscrete = true)]
    public partial ServiceStatus Status { get; internal set; }

    /// <inheritdoc />
    [State]
    public partial string? StatusMessage { get; internal set; }

    /// <summary>Gets the devices by node ID.</summary>
    [State]
    public partial Dictionary<int, ZWaveDevice> Devices { get; internal set; }

    /// <summary>Gets the node IDs of the network at the last connect and of the devices added since, without the controller's own node, also of hidden devices.</summary>
    [State(Position = 400)]
    [Category("Network")]
    public partial int[] NetworkNodeIds { get; internal set; }

    /// <inheritdoc />
    [State]
    public partial string? Manufacturer { get; internal set; }

    /// <inheritdoc />
    [State]
    public partial string? Model { get; internal set; }

    /// <inheritdoc />
    [State]
    public partial string? ProductCode { get; internal set; }

    /// <inheritdoc />
    public string? SerialNumber => null;

    /// <inheritdoc />
    public string? HardwareRevision => null;

    /// <summary>Gets the Serial API version of the stick.</summary>
    [State]
    public partial string? SoftwareVersion { get; internal set; }

    /// <inheritdoc />
    public string? AvailableSoftwareUpdate => null;

    /// <summary>Gets the Z-Wave library version of the stick, such as "Z-Wave 4.54".</summary>
    [State(Position = 403)]
    [Category("Network")]
    public partial string? LibraryVersion { get; internal set; }

    // The home ID of the stick at the last connect, written only by the background service; tracked so that the derived
    // properties that read it change.
    internal partial uint? ConnectedHomeId { get; set; }

    // The controller's own node ID at the last connect, written only by the background service; tracked so that the
    // derived texts that name nodes change.
    internal partial int? OwnNodeId { get; set; }

    /// <summary>Gets the home ID of the stick with all but its last byte masked, or null before the first connect.</summary>
    [Derived]
    [State(Position = 401)]
    [Category("Network")]
    public string? MaskedHomeId => ConnectedHomeId is { } homeId ? ZWaveFormatting.MaskHomeId(homeId) : null;

    /// <summary>Gets whether the stick belongs to another network than the configured one, so the device configurations are not applied.</summary>
    [Derived]
    [State(Position = 402, IsDiscrete = true)]
    [Category("Network")]
    public bool IsHomeIdMismatch => ConnectedHomeId is { } connected && HomeId is { } configured && connected != configured;

    /// <inheritdoc />
    [Derived]
    public string? Title => $"Z-Wave hub ({GetConnectionLabel()})";

    /// <inheritdoc />
    [Derived]
    public string IconName => IsConnected ? "Hub" : "HubOutlined";

    /// <inheritdoc />
    [Derived]
    public string? IconColor
    {
        get
        {
            if (IsConnected)
            {
                return "Success";
            }

            return Status == ServiceStatus.Error ? "Error" : null;
        }
    }

    internal TimeProvider TimeProvider { get; set; } = TimeProvider.System;

    internal Func<ZWaveHubSettings, IZWaveTransport> TransportFactory { get; set; } = static settings => settings.CreateTransport();

    internal ILogger Logger => _logger;

    internal ZWaveController? Controller => Volatile.Read(ref _controller);

    /// <summary>
    /// Runs a step that can throw only because of an observer or the logger, so that the steps after it run as well. The
    /// exception is logged if the logger works.
    /// </summary>
    internal void TryRun(Action step)
    {
        try
        {
            step();
        }
        catch (Exception exception)
        {
            TryLog(exception);
        }
    }

    internal ZWaveDeviceConfiguration? GetDeviceConfiguration(int nodeId) => IsHomeIdMismatch ? null : DeviceConfigurations.GetValueOrDefault(nodeId);

    private void TryLog(Exception exception)
    {
        try
        {
            _logger.LogWarning(exception, "An observer or the logger of the Z-Wave hub failed.");
        }
        catch (Exception)
        {
            // The logger itself failed; there is nowhere left to report the exception to.
        }
    }

    private string GetConnectionLabel()
    {
        if (PortName is { } portName)
        {
            return Path.GetFileName(portName);
        }

        return Host is { } host ? $"{host}:{Port}" : "not configured";
    }
}
