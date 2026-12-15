using Microsoft.Extensions.Logging;
using Namotion.Devices.Matter.Clusters;
using Namotion.Matter.Clusters;
using NodeData = Namotion.Matter.MatterNode;

namespace Namotion.Devices.Matter;

/// <summary>Updates a node subject in place from a node snapshot of the controller, and its availability.</summary>
internal static class MatterNodeReconciler
{
    /// <summary>
    /// Reconciles the clusters and devices of the node with the snapshot and applies its values: existing subjects are
    /// kept, missing ones are created and removed ones are dropped. A device whose device types or parent device changed
    /// is replaced. While the node or a bridged device is unavailable, its readings are null.
    /// </summary>
    public static void Reconcile(MatterNode subject, NodeData node, bool isControllerConnected, ILogger logger)
    {
        var clusters = MatterEndpointTree.GetClusters(node);
        var endpointDevices = MatterEndpointTree.GetDevices(node, clusters.Keys);
        var nodeClusters = ReconcileClusters(subject, 0, clusters.GetValueOrDefault((ushort)0) ?? [], subject.Clusters);
        var devices = new Dictionary<ushort, MatterDevice>();
        var topLevelDevices = new Dictionary<ushort, MatterDevice>();
        var parts = new Dictionary<ushort, Dictionary<ushort, MatterDevice>>();
        foreach (var endpointDevice in endpointDevices)
        {
            // Parents come first, so the parent device is already reconciled; only parents that form a cycle are not,
            // and the endpoint whose parent is missing becomes a top-level device.
            var parent = devices.GetValueOrDefault(endpointDevice.ParentDevice);
            var device = ReconcileDevice(subject, parent, endpointDevice, node);
            devices[endpointDevice.Endpoint] = device;
            device.Clusters = Keep(device.Clusters, ReconcileClusters(subject, endpointDevice.Endpoint, clusters[endpointDevice.Endpoint], device.Clusters));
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
        subject.Clusters = Keep(subject.Clusters, nodeClusters);
        foreach (var (endpoint, device) in devices)
        {
            device.Parts = Keep(device.Parts, parts.GetValueOrDefault(endpoint) ?? []);
        }

        subject.Devices = Keep(subject.Devices, topLevelDevices);
        subject.SetEndpointIndex(devices);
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
        if (!isConnected)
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
    private static MatterDevice ReconcileDevice(MatterNode subject, MatterDevice? parent, MatterEndpointDevice endpointDevice, NodeData node)
        => subject.FindDevice(endpointDevice.Endpoint) is { } existing &&
           ReferenceEquals(existing.ParentDevice, parent) && existing.DeviceTypes.SequenceEqual(endpointDevice.DeviceTypes)
            ? existing
            : MatterDeviceFactory.Create(subject, parent, endpointDevice.Endpoint, endpointDevice.DeviceTypes, node.Attributes);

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
