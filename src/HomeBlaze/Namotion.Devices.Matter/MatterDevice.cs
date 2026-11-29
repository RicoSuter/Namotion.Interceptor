using System.Globalization;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Devices;
using HomeBlaze.Abstractions.Networking;
using Namotion.Devices.Matter.Clusters;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry.Attributes;
using Namotion.Matter.Clusters;

namespace Namotion.Devices.Matter;

/// <summary>
/// A device on one endpoint of a node, with the raw clusters of the endpoint and its parts. The base of the device
/// classes and the class of device types without one.
/// </summary>
[InterceptorSubject]
public partial class MatterDevice : IDeviceInfo, IConnectionState, ITitleProvider, IIconProvider
{
    private static readonly TimeSpan IdentifyDuration = TimeSpan.FromSeconds(15);

    // The owner, kept in a field: a tracked property would attach the node under its own device.
    private readonly MatterNode _node;

    internal MatterDevice(MatterNode node, ushort endpoint, IReadOnlyList<uint> deviceTypes)
    {
        _node = node;
        EndpointNumber = endpoint;
        DeviceTypes = deviceTypes;
        Clusters = [];
        Parts = [];
    }

    /// <summary>Gets the endpoint number.</summary>
    public ushort EndpointNumber { get; }

    /// <summary>Gets the device type IDs of the endpoint, as its Descriptor cluster lists them; a change replaces the device.</summary>
    public IReadOnlyList<uint> DeviceTypes { get; }

    /// <summary>Gets the raw clusters of the endpoint by cluster ID.</summary>
    [State]
    public partial Dictionary<uint, MatterCluster> Clusters { get; internal set; }

    /// <summary>Gets the parts of the device, child endpoints that are not devices of their own, by endpoint number.</summary>
    [State]
    public partial Dictionary<ushort, MatterDevice> Parts { get; internal set; }

    /// <inheritdoc />
    [State]
    public partial bool IsConnected { get; internal set; }

    [Derived]
    public string? Title => GetTitle();

    [Derived]
    public string? IconName => IsConnected ? "Devices" : "DevicesOther";

    [Derived]
    public string? Manufacturer => BridgedInformation is { } bridged ? bridged.VendorName : _node.BasicInformation?.VendorName;

    [Derived]
    public string? Model => BridgedInformation is { } bridged ? bridged.ProductName : _node.BasicInformation?.ProductName;

    [Derived]
    public string? ProductCode => BridgedInformation is { } bridged ? bridged.PartNumber : _node.BasicInformation?.PartNumber;

    [Derived]
    public string? SerialNumber => BridgedInformation is { } bridged ? bridged.SerialNumber : _node.BasicInformation?.SerialNumber;

    [Derived]
    public string? HardwareRevision => BridgedInformation is { } bridged ? bridged.HardwareVersionString : _node.BasicInformation?.HardwareVersionString;

    [Derived]
    [PropertyAttribute(nameof(Identify), KnownAttributes.IsEnabled)]
    public bool Identify_IsEnabled => GetCluster<IdentifyCluster>(Namotion.Matter.Clusters.Identify.Id) is not null;

    internal bool IsBridged => Clusters.ContainsKey(BridgedDeviceBasicInformation.Id);

    private BridgedDeviceBasicInformationCluster? BridgedInformation => GetCluster<BridgedDeviceBasicInformationCluster>(BridgedDeviceBasicInformation.Id);

    /// <summary>Makes the device show itself, for example by blinking, for 15 seconds.</summary>
    /// <exception cref="NotSupportedException">The endpoint has no Identify cluster.</exception>
    [Operation]
    public Task IdentifyAsync(CancellationToken cancellationToken)
        => (GetCluster<IdentifyCluster>(Namotion.Matter.Clusters.Identify.Id) ?? throw new NotSupportedException("The device cannot identify itself."))
            .IdentifyAsync((int)IdentifyDuration.TotalSeconds, cancellationToken);

    /// <summary>
    /// The bridged node label, then the node label, then the product name. A top-level device without either label
    /// gets its endpoint number appended when the node has more than one such device, such as the outlets of a power
    /// strip.
    /// </summary>
    private string? GetTitle()
    {
        if (BridgedInformation?.NodeLabel is { Length: > 0 } bridgedLabel)
        {
            return bridgedLabel;
        }

        if (_node.BasicInformation?.NodeLabel is { Length: > 0 } nodeLabel)
        {
            return nodeLabel;
        }

        var productName = BridgedInformation?.ProductName ?? _node.BasicInformation?.ProductName;
        return productName is not null && IsUnlabeledSibling()
            ? string.Create(CultureInfo.InvariantCulture, $"{productName} {EndpointNumber}")
            : productName;
    }

    /// <summary>Gets whether this is a top-level device of a node that has more than one top-level device without a label.</summary>
    private bool IsUnlabeledSibling()
    {
        if (!_node.Devices.TryGetValue(EndpointNumber, out var device) || !ReferenceEquals(device, this))
        {
            return false;
        }

        var unlabeled = 0;
        foreach (var sibling in _node.Devices.Values)
        {
            if (sibling.BridgedInformation?.NodeLabel is not { Length: > 0 })
            {
                unlabeled++;
            }
        }

        return unlabeled > 1;
    }

    /// <summary>Gets a raw cluster of the endpoint, or null when the endpoint does not have it.</summary>
    private protected T? GetCluster<T>(uint clusterId)
        where T : MatterCluster
        => Clusters.GetValueOrDefault(clusterId) as T;

    /// <summary>Handles a Matter event of one of the device's clusters, after the cluster published it.</summary>
    internal virtual void OnEvent(MatterEvent matterEvent)
    {
    }

    /// <summary>Sets the readings the device holds itself, beyond its clusters, to null while it is unavailable.</summary>
    internal virtual void ClearReadings()
    {
    }
}
