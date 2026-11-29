using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Devices;
using HomeBlaze.Abstractions.Networking;
using Namotion.Devices.Matter.Clusters;
using Namotion.Interceptor.Attributes;
using Namotion.Matter;
using Namotion.Matter.Clusters;

namespace Namotion.Devices.Matter;

/// <summary>
/// A commissioned Matter node: its identity from the Basic Information cluster of endpoint 0, the raw clusters of
/// endpoint 0 and its top-level devices.
/// </summary>
[InterceptorSubject]
public partial class MatterNode : IDeviceInfo, IConnectionState, ITitleProvider, IIconProvider
{
    // The owner, kept in a field: a tracked property would attach the controller under its own node.
    private readonly MatterController _controller;

    // Every device and part by endpoint; replaced by the reconciliation, read by the event consumer on the same thread.
    private Dictionary<ushort, MatterDevice> _endpoints = [];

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

    internal BasicInformationCluster? BasicInformation => Clusters.GetValueOrDefault(Namotion.Matter.Clusters.BasicInformation.Id) as BasicInformationCluster;

    /// <summary>Decommissions the node and removes it from the controller.</summary>
    /// <exception cref="InvalidOperationException">The controller is not connected, or its connection closed.</exception>
    [Operation(Title = "Remove", Purpose = OperationPurpose.Delete, RequiresConfirmation = true)]
    public Task RemoveAsync(CancellationToken cancellationToken)
        => _controller.RequestAsync(connection => connection.RemoveNodeAsync(NodeId, cancellationToken));

    /// <summary>Gets the device or part on an endpoint, or null.</summary>
    internal MatterDevice? FindDevice(ushort endpoint) => _endpoints.GetValueOrDefault(endpoint);

    /// <summary>Gets a cluster of an endpoint, endpoint 0 included, or null.</summary>
    internal MatterCluster? FindCluster(ushort endpoint, uint clusterId)
        => endpoint == 0 ? Clusters.GetValueOrDefault(clusterId) : FindDevice(endpoint)?.Clusters.GetValueOrDefault(clusterId);

    internal void SetEndpointIndex(Dictionary<ushort, MatterDevice> devices) => _endpoints = devices;

    /// <summary>Gets the controller connection.</summary>
    /// <exception cref="InvalidOperationException">The controller is not connected.</exception>
    internal IMatterController GetConnection() => _controller.GetConnection();
}
