using System.Globalization;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.Abstractions.Devices;
using HomeBlaze.Abstractions.Networking;
using Namotion.Devices.Matter.Capabilities;
using Namotion.Devices.Matter.Clusters;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry.Attributes;
using Namotion.Matter.Clusters;

namespace Namotion.Devices.Matter;

/// <summary>
/// A device on one endpoint of a node, with the raw clusters of the endpoint and its parts. The base of the device
/// classes and the class of device types without one.
/// </summary>
[InterceptorSubject]
public partial class MatterDevice : IDeviceInfo, ISoftwareState, IConnectionState, ITitleProvider, IIconProvider
{
    private static readonly TimeSpan IdentifyDuration = TimeSpan.FromSeconds(15);

    // The owners, kept in fields: a tracked property would attach the node or the parent device under its own device.
    private readonly MatterNode _node;
    private readonly MatterDevice? _parent;

    internal MatterDevice(MatterNode node, MatterDevice? parent, ushort endpoint, IReadOnlyList<uint> deviceTypes)
    {
        _node = node;
        _parent = parent;
        EndpointNumber = endpoint;
        DeviceTypes = deviceTypes;
        Clusters = [];
        Parts = [];
    }

    /// <summary>Gets the endpoint number.</summary>
    public ushort EndpointNumber { get; }

    /// <summary>Gets the device type IDs of the endpoint, as its Descriptor cluster lists them; a change, or a change of the parent device, replaces the device.</summary>
    public IReadOnlyList<uint> DeviceTypes { get; }

    /// <summary>Gets the raw clusters of the endpoint by cluster ID.</summary>
    [State]
    public partial Dictionary<uint, MatterCluster> Clusters { get; internal set; }

    /// <summary>Gets the parts of the device, child endpoints that are not devices of their own, by endpoint number.</summary>
    [State]
    public partial Dictionary<ushort, MatterDevice> Parts { get; internal set; }

    /// <summary>Gets the battery of a Power Source cluster with the Battery feature on the endpoint, or null.</summary>
    [State]
    public partial MatterBattery? Battery { get; internal set; }

    /// <summary>Gets the meter of the electrical measurement clusters of the endpoint, or null.</summary>
    [State]
    public partial MatterElectricalMeter? Meter { get; internal set; }

    /// <inheritdoc />
    [State]
    public partial bool IsConnected { get; internal set; }

    [Derived]
    public string? Title => GetTitle();

    [Derived]
    public virtual string? IconName => IsConnected ? "Devices" : "DevicesOther";

    [Derived]
    public virtual string? IconColor => null;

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
    public string? SoftwareVersion => BridgedInformation is { } bridged ? bridged.SoftwareVersionString : _node.BasicInformation?.SoftwareVersionString;

    /// <summary>Gets null: the controller does not check for software updates.</summary>
    public string? AvailableSoftwareUpdate => null;

    [Derived]
    [PropertyAttribute("Identify", KnownAttributes.IsEnabled)]
    public bool Identify_IsEnabled => IdentifyCluster is not null;

    /// <summary>Gets the device whose part this device is, or null for a top-level device.</summary>
    internal MatterDevice? ParentDevice => _parent;

    private IdentifyCluster? IdentifyCluster => GetCluster<IdentifyCluster>(Namotion.Matter.Clusters.Identify.Id);

    /// <summary>Gets the Bridged Device Basic Information of this device's own endpoint, or null.</summary>
    internal BridgedDeviceBasicInformationCluster? OwnBridgedInformation => GetCluster<BridgedDeviceBasicInformationCluster>(BridgedDeviceBasicInformation.Id);

    /// <summary>Gets the identity of a bridged device: of this device, else of its nearest ancestor that has one, else null.</summary>
    private BridgedDeviceBasicInformationCluster? BridgedInformation => OwnBridgedInformation ?? _parent?.BridgedInformation;

    /// <summary>Makes the device show itself, for example by blinking, for 15 seconds.</summary>
    /// <exception cref="InvalidOperationException">The device is not connected, or the controller is not connected or its connection ended.</exception>
    /// <exception cref="NotSupportedException">The endpoint has no Identify cluster.</exception>
    [Operation(Title = "Identify")]
    public Task IdentifyAsync(CancellationToken cancellationToken)
        => RequireCluster<IdentifyCluster>(Namotion.Matter.Clusters.Identify.Id).IdentifyAsync(IdentifyDuration, cancellationToken);

    /// <summary>
    /// Gets the device's own name, its bridged node label, else a fallback: for a bridged device its bridged product
    /// name, for a part of a bridged device the name of that device, for any other device the node label, else the
    /// node's product name. A fallback gets the endpoint number appended when a sibling has the same name, such as an
    /// outlet of a power strip; a bridged device without a bridged name takes the node's name with its endpoint number.
    /// </summary>
    private string? GetTitle()
    {
        var (name, isOwnName, isNodeNameOfBridgedDevice) = GetName();
        if (name is null || isOwnName)
        {
            return name;
        }

        return isNodeNameOfBridgedDevice || HasSiblingNamed(name)
            ? string.Create(CultureInfo.InvariantCulture, $"{name} {EndpointNumber}")
            : name;
    }

    private (string? Name, bool IsOwnName, bool IsNodeNameOfBridgedDevice) GetName()
    {
        if (OwnBridgedInformation?.NodeLabel is { Length: > 0 } label)
        {
            return (label, true, false);
        }

        var basicInformation = _node.BasicInformation;
        var nodeName = NullIfEmpty(basicInformation?.NodeLabel) ?? NullIfEmpty(basicInformation?.ProductName);
        if (BridgedInformation is { } bridged)
        {
            // The node's name names the bridge, so a bridged device takes it only with its endpoint number.
            return (NullIfEmpty(bridged.NodeLabel) ?? NullIfEmpty(bridged.ProductName)) is { } bridgedName
                ? (bridgedName, false, false)
                : (nodeName, false, true);
        }

        return (nodeName, false, false);
    }

    private static string? NullIfEmpty(string? text) => string.IsNullOrEmpty(text) ? null : text;

    /// <summary>Gets whether another device of the same collection, the node's devices or the parent's parts, has the name.</summary>
    private bool HasSiblingNamed(string name)
    {
        var siblings = _parent is null ? _node.Devices : _parent.Parts;
        if (!siblings.TryGetValue(EndpointNumber, out var device) || !ReferenceEquals(device, this))
        {
            return false;
        }

        foreach (var sibling in siblings.Values)
        {
            if (!ReferenceEquals(sibling, this) && sibling.GetName().Name == name)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Gets a raw cluster of the endpoint, or null when the endpoint does not have it.</summary>
    private protected T? GetCluster<T>(uint clusterId)
        where T : MatterCluster
        => Clusters.GetValueOrDefault(clusterId) as T;

    /// <summary>
    /// Gets a raw cluster of the endpoint for an operation, checking first that the device is connected: while it is not,
    /// its feature maps and ranges are null, which would read as a missing capability.
    /// </summary>
    /// <exception cref="InvalidOperationException">The device is not connected.</exception>
    /// <exception cref="NotSupportedException">The endpoint does not have the cluster.</exception>
    private protected T RequireCluster<T>(uint clusterId)
        where T : MatterCluster
    {
        if (!IsConnected)
        {
            throw new InvalidOperationException("The device is not connected.");
        }

        return GetCluster<T>(clusterId) ?? throw new NotSupportedException($"The device has no {typeof(T).Name[..^"Cluster".Length]} cluster.");
    }

    /// <summary>Handles a Matter event of one of the device's clusters, after the cluster published it; an observer that throws is logged.</summary>
    internal virtual void OnEvent(MatterEvent matterEvent, ILogger logger)
    {
    }

    /// <summary>Completes the events of the device and its clusters once it is removed or replaced; its parts are completed on their own.</summary>
    internal virtual void CompleteEvents(ILogger logger)
    {
        foreach (var cluster in Clusters.Values)
        {
            cluster.CompleteEvents(logger);
        }
    }

    /// <summary>Sets the readings the device holds itself, beyond its clusters, to null while it is unavailable.</summary>
    internal virtual void ClearReadings()
    {
    }

    /// <summary>Sets the readings the device holds itself, beyond its clusters, to their state once it is available.</summary>
    internal virtual void RestoreReadings()
    {
    }
}
