using System.ComponentModel;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.Abstractions.Devices;
using HomeBlaze.Abstractions.Networking;
using Namotion.Devices.Matter.Capabilities;
using Namotion.Devices.Matter.Clusters;
using Namotion.Devices.Matter.Devices;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Attributes;
using Namotion.Matter;
using Namotion.Matter.Clusters;

namespace Namotion.Devices.Matter;

/// <summary>
/// A commissioned Matter node: its identity from the Basic Information cluster of endpoint 0, the raw clusters of
/// endpoint 0 and its top-level devices.
/// </summary>
[InterceptorSubject]
public partial class MatterNode : IDeviceInfo, ISoftwareState, IConnectionState, ITitleProvider, IIconProvider
{
    // The owner, kept in a field: a tracked property would attach the controller under its own node.
    private readonly MatterController _controller;

    // Every device and part by endpoint; replaced by the reconciliation, read by the event consumer on the same thread.
    private Dictionary<ushort, MatterDevice> _endpoints = [];

    // The number of the last event applied and the identity of the device it came from, used by the event consumer only.
    private ulong? _lastEventNumber;
    private string? _identity;

    internal MatterNode(MatterController controller, ulong nodeId)
    {
        _controller = controller;
        NodeId = nodeId;
        Clusters = [];
        Devices = [];
    }

    /// <summary>Gets the node ID.</summary>
    public ulong NodeId { get; }

    /// <summary>Gets the raw clusters of endpoint 0 by cluster ID.</summary>
    [State]
    public partial Dictionary<uint, MatterCluster> Clusters { get; internal set; }

    /// <summary>Gets the top-level devices by endpoint number.</summary>
    [State]
    public partial Dictionary<ushort, MatterDevice> Devices { get; internal set; }

    /// <summary>Gets the battery of a Power Source cluster with the Battery feature on endpoint 0, or null.</summary>
    [State]
    public partial MatterBattery? Battery { get; internal set; }

    /// <summary>Gets the meter of the electrical measurement clusters of endpoint 0, or null.</summary>
    [State]
    public partial MatterElectricalMeter? Meter { get; internal set; }

    /// <inheritdoc />
    [State]
    public partial bool IsConnected { get; internal set; }

    [Derived]
    public string? Title => BasicInformation?.NodeLabel is { Length: > 0 } label ? label : BasicInformation?.ProductName;

    [Derived]
    public string IconName => IsConnected ? "Hub" : "LinkOff";

    [Derived]
    public string? IconColor => IsConnected ? "Success" : null;

    [Derived]
    public string? Manufacturer => BasicInformation?.VendorName;

    [Derived]
    public string? Model => BasicInformation?.ProductName;

    [Derived]
    public string? ProductCode => BasicInformation?.PartNumber;

    [Derived]
    public string? SerialNumber => BasicInformation?.SerialNumber;

    [Derived]
    public string? HardwareRevision => BasicInformation?.HardwareVersionString;

    [Derived]
    public string? SoftwareVersion => BasicInformation?.SoftwareVersionString;

    /// <summary>Gets null: the controller does not check for software updates.</summary>
    public string? AvailableSoftwareUpdate => null;

    /// <summary>
    /// Gets the Thread signal strength in dBm from the neighbor table the node reports: for a minimal or sleepy end device
    /// the link to its parent, for a router or a full end device the strongest link to a neighbor router; null for a
    /// node on another network, while the table is not reported or when it lists no such neighbor.
    /// </summary>
    [Derived]
    [State(Unit = StateUnit.DecibelMilliwatt, Position = 865)]
    [Category("Network")]
    public int? SignalStrength => MatterConversions.ToSignalStrength(ThreadNetworkDiagnostics?.NeighborTable);

    internal BasicInformationCluster? BasicInformation => Clusters.GetValueOrDefault(Namotion.Matter.Clusters.BasicInformation.Id) as BasicInformationCluster;

    private ThreadNetworkDiagnosticsCluster? ThreadNetworkDiagnostics
        => Clusters.GetValueOrDefault(Namotion.Matter.Clusters.ThreadNetworkDiagnostics.Id) as ThreadNetworkDiagnosticsCluster;

    /// <summary>Decommissions the node and removes it from the controller.</summary>
    /// <exception cref="InvalidOperationException">The controller is not connected, or its connection ended.</exception>
    [Operation(Title = "Remove", Purpose = OperationPurpose.Delete, RequiresConfirmation = true)]
    public Task RemoveAsync(CancellationToken cancellationToken)
        => _controller.RequestAsync(connection => connection.RemoveNodeAsync(NodeId, cancellationToken));

    /// <summary>Gets the device or part on an endpoint, or null.</summary>
    internal MatterDevice? FindDevice(ushort endpoint) => _endpoints.GetValueOrDefault(endpoint);

    /// <summary>Gets a cluster of an endpoint, endpoint 0 included, or null.</summary>
    internal MatterCluster? FindCluster(ushort endpoint, uint clusterId)
        => endpoint == 0 ? Clusters.GetValueOrDefault(clusterId) : FindDevice(endpoint)?.Clusters.GetValueOrDefault(clusterId);

    /// <summary>Gets every device and part by endpoint.</summary>
    internal IReadOnlyDictionary<ushort, MatterDevice> Endpoints => _endpoints;

    internal void SetEndpointIndex(Dictionary<ushort, MatterDevice> devices) => _endpoints = devices;

    /// <summary>
    /// Gets whether an event is newer than the last one applied, and records it; matter.js resubscribes from the last
    /// event number it stored, so after a server restart that did not store it, events can arrive again.
    /// </summary>
    internal bool TryAcceptEvent(ulong eventNumber)
    {
        if (eventNumber <= _lastEventNumber)
        {
            return false;
        }

        _lastEventNumber = eventNumber;
        return true;
    }

    /// <summary>Forgets the last event number once the node ID is commissioned again, whose device numbers its events anew.</summary>
    internal void ResetEventNumber() => _lastEventNumber = null;

    /// <summary>
    /// Records the identity of the device behind the node ID and forgets the last event number when it changed, such as
    /// after the server's storage was wiped and another device got the node ID; a null identity, which the node does not
    /// report yet, changes nothing.
    /// </summary>
    internal void UpdateIdentity(string? identity)
    {
        if (identity is null)
        {
            return;
        }

        if (_identity is not null && _identity != identity)
        {
            _lastEventNumber = null;
        }

        _identity = identity;
    }

    /// <summary>Completes the events of the node's clusters, devices and parts once it is removed.</summary>
    internal void CompleteEvents(ILogger logger)
    {
        foreach (var cluster in Clusters.Values)
        {
            cluster.CompleteEvents(logger);
        }

        foreach (var device in _endpoints.Values)
        {
            device.CompleteEvents(logger);
        }
    }

    /// <summary>Gets the controller that sends the node's requests.</summary>
    internal MatterController Controller => _controller;
}
