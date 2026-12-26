using Microsoft.Extensions.Logging;
using Namotion.Devices.Matter.Capabilities;
using Namotion.Devices.Matter.Clusters;
using Namotion.Devices.Matter.Devices;
using Namotion.Matter;
using Namotion.Matter.Clusters;
using Namotion.Matter.Values;
using NodeData = Namotion.Matter.MatterNode;

namespace Namotion.Devices.Matter.Runtime;

/// <summary>Updates a node subject in place from a node snapshot of the controller, and its availability.</summary>
internal static class MatterNodeReconciler
{
    /// <summary>
    /// Reconciles the clusters and devices of the node with the snapshot and applies its values: existing subjects are
    /// kept, missing ones are created and removed ones are dropped. A device whose device types or parent device changed
    /// is replaced, and the battery and meter follow their clusters. While the node or a bridged device is unavailable, its
    /// readings are null.
    /// </summary>
    /// <exception cref="FormatException">The endpoint parents form a cycle; the subject is left unchanged.</exception>
    public static void Reconcile(MatterNode subject, NodeData node, bool isControllerConnected, ILogger logger)
    {
        var clusters = MatterEndpointTree.GetClusters(node);
        var endpointDevices = MatterEndpointTree.GetDevices(node, clusters.Keys);
        subject.UpdateIdentity(GetIdentity(node));
        var nodeClusters = ReconcileClusters(subject, 0, clusters.GetValueOrDefault((ushort)0) ?? [], subject.Clusters);
        var devices = new Dictionary<ushort, MatterDevice>();
        var topLevelDevices = new Dictionary<ushort, MatterDevice>();
        var parts = new Dictionary<ushort, Dictionary<ushort, MatterDevice>>();
        List<MatterCluster>? removedClusters = null;
        foreach (var endpointDevice in endpointDevices)
        {
            // Parents come first, so the parent device is already reconciled.
            var parent = devices.GetValueOrDefault(endpointDevice.ParentDevice);
            var device = ReconcileDevice(subject, parent, endpointDevice, node, logger);
            devices[endpointDevice.Endpoint] = device;
            var previousClusters = device.Clusters;
            device.Clusters = Keep(previousClusters, ReconcileClusters(subject, endpointDevice.Endpoint, clusters[endpointDevice.Endpoint], previousClusters));
            AddRemoved(ref removedClusters, previousClusters, device.Clusters);
            if (parent is null)
            {
                topLevelDevices[endpointDevice.Endpoint] = device;
            }
            else
            {
                GetOrAdd(parts, parent.EndpointNumber)[endpointDevice.Endpoint] = device;
            }
        }

        // Values before structure: a new subject attaches with its values, so its derived values are computed once.
        var isNodeConnected = isControllerConnected && node.Available;
        ApplyValues(nodeClusters.Values, isNodeConnected, node, logger);
        foreach (var device in topLevelDevices.Values)
        {
            ApplyDeviceValues(device, isNodeConnected, node, parts, logger);
        }

        subject.IsConnected = isNodeConnected;
        var previousNodeClusters = subject.Clusters;
        subject.Clusters = Keep(previousNodeClusters, nodeClusters);
        AddRemoved(ref removedClusters, previousNodeClusters, subject.Clusters);
        foreach (var (endpoint, device) in devices)
        {
            device.Parts = Keep(device.Parts, parts.GetValueOrDefault(endpoint) ?? []);
        }

        subject.Devices = Keep(subject.Devices, topLevelDevices);
        var previousEndpoints = subject.Endpoints;
        subject.SetEndpointIndex(devices);
        MatterCapabilityReconciler.Reconcile(subject, devices, node, clusters.Keys, logger);

        CompleteRemoved(removedClusters, previousEndpoints, devices, logger);
    }

    /// <summary>Marks the node and its devices as unavailable and sets their readings to null, once the controller lost its connection.</summary>
    public static void Disconnect(MatterNode subject)
    {
        subject.IsConnected = false;
        ClearReadings(subject.Clusters.Values);
        foreach (var device in subject.Devices.Values)
        {
            Disconnect(device);
        }
    }

    /// <summary>Marks a device and its parts as unavailable and sets their readings to null.</summary>
    public static void Disconnect(MatterDevice device)
    {
        device.IsConnected = false;
        device.ClearReadings();
        ClearReadings(device.Clusters.Values);
        foreach (var part in device.Parts.Values)
        {
            Disconnect(part);
        }
    }

    /// <summary>Marks the node, its devices and their parts as unavailable and keeps their readings, once the controller stops.</summary>
    public static void MarkDisconnected(MatterNode subject)
    {
        subject.IsConnected = false;
        foreach (var device in subject.Endpoints.Values)
        {
            device.IsConnected = false;
        }
    }

    /// <summary>
    /// Gets the identity of the device behind a node: its UniqueID, else its vendor ID, product ID and serial number, or
    /// null while it reports none of them.
    /// </summary>
    private static string? GetIdentity(NodeData node)
    {
        var attributes = node.Attributes;
        if (attributes.TryGetValue(new AttributePath(0, BasicInformation.Id, BasicInformation.Attributes.UniqueId), out var uniqueId) &&
            uniqueId.Kind == MatterValueKind.String && uniqueId.GetString() is { Length: > 0 } id)
        {
            return "UniqueID " + id;
        }

        var vendorId = attributes.GetValueOrDefault(new AttributePath(0, BasicInformation.Id, BasicInformation.Attributes.VendorId));
        var productId = attributes.GetValueOrDefault(new AttributePath(0, BasicInformation.Id, BasicInformation.Attributes.ProductId));
        var serialNumber = attributes.GetValueOrDefault(new AttributePath(0, BasicInformation.Id, BasicInformation.Attributes.SerialNumber));
        return vendorId.IsNull && productId.IsNull && serialNumber.IsNull ? null : $"{vendorId}/{productId}/{serialNumber}";
    }

    /// <summary>Gets whether a cluster holds the identity or structure of an endpoint, which stay while it is unavailable.</summary>
    public static bool IsIdentityCluster(uint clusterId)
        => clusterId is Descriptor.Id or BasicInformation.Id or BridgedDeviceBasicInformation.Id;

    private static void ApplyDeviceValues(
        MatterDevice device, bool isParentConnected, NodeData node, Dictionary<ushort, Dictionary<ushort, MatterDevice>> parts, ILogger logger)
    {
        // A bridged device is available while its bridge is and it is reachable, so its Bridged Device Basic Information
        // is applied first, and only once.
        var bridgedInformation = device.Clusters.GetValueOrDefault(BridgedDeviceBasicInformation.Id) as BridgedDeviceBasicInformationCluster;
        bridgedInformation?.ApplySnapshot(node.Attributes, logger);
        var isConnected = isParentConnected && bridgedInformation?.Reachable != false;
        ApplyValues(device.Clusters.Values, isConnected, node, logger, appliedCluster: bridgedInformation);
        if (isConnected)
        {
            device.RestoreReadings();
        }
        else
        {
            device.ClearReadings();
        }

        device.IsConnected = isConnected;
        foreach (var part in parts.GetValueOrDefault(device.EndpointNumber)?.Values ?? Enumerable.Empty<MatterDevice>())
        {
            ApplyDeviceValues(part, isConnected, node, parts, logger);
        }
    }

    private static void ApplyValues(IEnumerable<MatterCluster> clusters, bool isConnected, NodeData node, ILogger logger, MatterCluster? appliedCluster = null)
    {
        foreach (var cluster in clusters)
        {
            if (ReferenceEquals(cluster, appliedCluster))
            {
                continue;
            }

            if (isConnected || IsIdentityCluster(cluster.ClusterId))
            {
                cluster.ApplySnapshot(node.Attributes, logger);
            }
            else
            {
                cluster.Clear();
            }
        }
    }

    private static void ClearReadings(IEnumerable<MatterCluster> clusters)
    {
        foreach (var cluster in clusters.Where(cluster => !IsIdentityCluster(cluster.ClusterId)))
        {
            cluster.Clear();
        }
    }

    /// <summary>Gets the existing device of an endpoint when its parent and device types are unchanged, else a new device.</summary>
    private static MatterDevice ReconcileDevice(MatterNode subject, MatterDevice? parent, MatterEndpointDevice endpointDevice, NodeData node, ILogger logger)
        => subject.FindDevice(endpointDevice.Endpoint) is { } existing &&
           ReferenceEquals(existing.ParentDevice, parent) && existing.DeviceTypes.SequenceEqual(endpointDevice.DeviceTypes)
            ? existing
            : MatterDeviceFactory.Create(subject, parent, endpointDevice.Endpoint, endpointDevice.DeviceTypes, node, logger);

    private static Dictionary<uint, MatterCluster> ReconcileClusters(
        MatterNode node, ushort endpoint, IReadOnlyList<uint> clusterIds, Dictionary<uint, MatterCluster> existing)
    {
        var clusters = new Dictionary<uint, MatterCluster>(clusterIds.Count);
        foreach (var clusterId in clusterIds)
        {
            // A cluster without a generated subject, such as a manufacturer-specific one, is not exposed (issue #1061).
            if ((existing.GetValueOrDefault(clusterId) ?? MatterClusterFactory.TryCreate(clusterId, node, endpoint)) is { } cluster)
            {
                clusters[clusterId] = cluster;
            }
        }

        return clusters;
    }

    /// <summary>
    /// Completes the events of removed clusters and of removed or replaced devices, last, once the tree is in its new
    /// shape, so that their observers learn that no more events come.
    /// </summary>
    private static void CompleteRemoved(
        List<MatterCluster>? removedClusters, IReadOnlyDictionary<ushort, MatterDevice> previousEndpoints, Dictionary<ushort, MatterDevice> devices, ILogger logger)
    {
        foreach (var cluster in removedClusters ?? Enumerable.Empty<MatterCluster>())
        {
            cluster.CompleteEvents(logger);
        }

        foreach (var (endpoint, previous) in previousEndpoints)
        {
            if (!devices.TryGetValue(endpoint, out var device) || !ReferenceEquals(device, previous))
            {
                previous.CompleteEvents(logger);
            }
        }
    }

    /// <summary>Adds the clusters of <paramref name="previous"/> that <paramref name="next"/> does not hold.</summary>
    private static void AddRemoved(ref List<MatterCluster>? removed, Dictionary<uint, MatterCluster> previous, Dictionary<uint, MatterCluster> next)
    {
        if (ReferenceEquals(previous, next))
        {
            return;
        }

        foreach (var (clusterId, cluster) in previous)
        {
            if (!next.TryGetValue(clusterId, out var kept) || !ReferenceEquals(kept, cluster))
            {
                (removed ??= []).Add(cluster);
            }
        }
    }

    /// <summary>Returns the current dictionary when it holds the same entries, so that an unchanged collection is not replaced.</summary>
    private static Dictionary<TKey, TValue> Keep<TKey, TValue>(Dictionary<TKey, TValue> current, Dictionary<TKey, TValue> next)
        where TKey : notnull
        where TValue : class
        => current.Count == next.Count && next.All(entry => current.TryGetValue(entry.Key, out var value) && ReferenceEquals(value, entry.Value))
            ? current
            : next;

    private static Dictionary<ushort, MatterDevice> GetOrAdd(Dictionary<ushort, Dictionary<ushort, MatterDevice>> parts, ushort endpoint)
    {
        if (!parts.TryGetValue(endpoint, out var deviceParts))
        {
            deviceParts = [];
            parts[endpoint] = deviceParts;
        }

        return deviceParts;
    }
}
