using System.Globalization;
using Microsoft.Extensions.Logging;
using Namotion.Matter;
using Namotion.Matter.Clusters;
using NodeData = Namotion.Matter.MatterNode;

namespace Namotion.Devices.Matter.Runtime;

/// <summary>
/// Decides which endpoints of a node become devices and where they sit, from the server's endpoint parents, which
/// matterjs-server sends since schema version 14, the oldest this client supports.
/// </summary>
internal static class MatterEndpointTree
{
    /// <summary>
    /// Gets the cluster IDs of each endpoint in ascending order, ordered by endpoint: the Descriptor ServerList, or the
    /// clusters the attributes name when an endpoint reports no ServerList.
    /// </summary>
    public static SortedDictionary<ushort, IReadOnlyList<uint>> GetClusters(NodeData node)
    {
        var clusters = new SortedDictionary<ushort, IReadOnlyList<uint>>();
        foreach (var path in node.Attributes.Keys)
        {
            if (clusters.ContainsKey(path.Endpoint))
            {
                continue;
            }

            var clusterIds = node.Attributes.TryGetValue(new AttributePath(path.Endpoint, Descriptor.Id, Descriptor.Attributes.ServerList), out var serverList) && !serverList.IsNull
                ? serverList.GetList(static item => item.GetUInt32())
                : node.Attributes.Keys.Where(candidate => candidate.Endpoint == path.Endpoint).Select(candidate => candidate.Cluster);
            clusters[path.Endpoint] = clusterIds.Distinct().Order().ToArray();
        }

        return clusters;
    }

    /// <summary>
    /// Gets the endpoints that become devices, parents before their parts. An endpoint whose parent the server does not
    /// know yet, or whose parent is not an endpoint of the node, is a top-level device.
    /// </summary>
    /// <exception cref="FormatException">The endpoint parents form a cycle.</exception>
    public static IReadOnlyList<MatterEndpointDevice> GetDevices(NodeData node, IEnumerable<ushort> endpoints)
    {
        ThrowIfCyclic(node);
        var deviceTypes = endpoints.Where(endpoint => endpoint != 0).ToDictionary(endpoint => endpoint, endpoint => ReadDeviceTypes(node, endpoint));
        var devices = new Dictionary<ushort, MatterEndpointDevice>();
        foreach (var (endpoint, types) in deviceTypes)
        {
            if (!IsSkipped(types))
            {
                devices[endpoint] = new MatterEndpointDevice(endpoint, GetParentDevice(node, endpoint, deviceTypes), types);
            }
        }

        // Parents first, so that a part can be added to a device that exists.
        return devices.Values.OrderBy(device => GetDepth(device, devices)).ThenBy(device => device.Endpoint).ToArray();
    }

    /// <summary>An Aggregator that is not also a Bridged Node only groups bridged devices: its children attach to its parent.</summary>
    private static bool IsSkipped(IReadOnlyList<uint> deviceTypes)
        => deviceTypes.Contains(DeviceTypes.Aggregator) && !deviceTypes.Contains(DeviceTypes.BridgedNode);

    /// <exception cref="FormatException">The endpoint parents form a cycle.</exception>
    private static void ThrowIfCyclic(NodeData node)
    {
        foreach (var endpoint in node.EndpointParents.Keys)
        {
            // Without a cycle, every chain of parents reaches 0 or an endpoint without a parent within as many steps as there are parents.
            var parent = endpoint;
            var steps = 0;
            while (node.EndpointParents.TryGetValue(parent, out parent) && parent != 0)
            {
                if (++steps > node.EndpointParents.Count)
                {
                    throw new FormatException(string.Create(CultureInfo.InvariantCulture, $"The endpoint parents of node {node.NodeId} form a cycle through endpoint {endpoint}."));
                }
            }
        }
    }

    private static ushort GetParentDevice(NodeData node, ushort endpoint, Dictionary<ushort, IReadOnlyList<uint>> deviceTypes)
    {
        var parent = node.EndpointParents.GetValueOrDefault(endpoint);
        while (parent != 0 && deviceTypes.TryGetValue(parent, out var types) && IsSkipped(types))
        {
            parent = node.EndpointParents.GetValueOrDefault(parent);
        }

        return deviceTypes.ContainsKey(parent) ? parent : (ushort)0;
    }

    private static int GetDepth(MatterEndpointDevice device, Dictionary<ushort, MatterEndpointDevice> devices)
    {
        var depth = 0;
        for (var parent = device.ParentDevice; parent != 0; parent = devices[parent].ParentDevice)
        {
            depth++;
        }

        return depth;
    }

    /// <summary>Gets the device type IDs of an endpoint from its Descriptor, or none while it reports no DeviceTypeList.</summary>
    public static IReadOnlyList<uint> ReadDeviceTypes(NodeData node, ushort endpoint)
        => node.Attributes.TryGetValue(new AttributePath(endpoint, Descriptor.Id, Descriptor.Attributes.DeviceTypeList), out var value) && !value.IsNull
            ? value.GetList(static item => Descriptor.DeviceTypeStruct.Read(item).DeviceType)
            : [];

    /// <summary>
    /// Gets the FeatureMap of a cluster from the node's snapshot, which keeps it while the node is unavailable, or null
    /// while it is not reported or cannot be read, which is logged.
    /// </summary>
    public static uint? ReadFeatureMap(NodeData node, ushort endpoint, uint clusterId, ILogger logger)
    {
        if (!node.Attributes.TryGetValue(new AttributePath(endpoint, clusterId, Globals.Attributes.FeatureMap), out var value) || value.IsNull)
        {
            return null;
        }

        try
        {
            return value.GetUInt32();
        }
        catch (Exception exception) when (exception is FormatException or InvalidOperationException)
        {
            logger.LogWarning(exception, "Ignored the FeatureMap of cluster {ClusterId} on endpoint {Endpoint} of Matter node {NodeId}.", clusterId, endpoint, node.NodeId);
            return null;
        }
    }
}
