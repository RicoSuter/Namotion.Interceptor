using Namotion.Matter;
using Namotion.Matter.Clusters;
using NodeData = Namotion.Matter.MatterNode;

namespace Namotion.Devices.Matter;

/// <summary>An endpoint other than 0 that becomes a device.</summary>
/// <param name="Endpoint">The endpoint number.</param>
/// <param name="ParentDevice">The endpoint of the device whose part it is, or 0 for a top-level device.</param>
/// <param name="DeviceTypes">The device type IDs from the endpoint's Descriptor cluster.</param>
internal sealed record MatterEndpointDevice(ushort Endpoint, ushort ParentDevice, IReadOnlyList<uint> DeviceTypes);

/// <summary>
/// Decides which endpoints of a node become devices and where they sit, from the server's endpoint parents, or from the
/// Descriptor PartsList when the node has none.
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

    /// <summary>Gets the endpoints that become devices, parents before their parts.</summary>
    public static IReadOnlyList<MatterEndpointDevice> GetDevices(NodeData node, IEnumerable<ushort> endpoints)
    {
        var endpointList = endpoints.Where(endpoint => endpoint != 0).ToArray();
        var deviceTypes = endpointList.ToDictionary(endpoint => endpoint, endpoint => ReadDeviceTypes(node, endpoint));
        var partsLists = endpointList.ToDictionary(endpoint => endpoint, endpoint => ReadPartsList(node, endpoint));

        var devices = new List<MatterEndpointDevice>();
        foreach (var endpoint in endpointList)
        {
            if (!IsSkipped(deviceTypes[endpoint]))
            {
                devices.Add(new MatterEndpointDevice(endpoint, GetParentDevice(node, endpoint, deviceTypes, partsLists), deviceTypes[endpoint]));
            }
        }

        // Parents first, so that a part can be added to a device that exists.
        return devices.OrderBy(device => GetDepth(device, devices)).ThenBy(device => device.Endpoint).ToArray();
    }

    /// <summary>An Aggregator that is not also a Bridged Node only groups bridged devices: its children attach to its parent.</summary>
    private static bool IsSkipped(IReadOnlyList<uint> deviceTypes)
        => deviceTypes.Contains(DeviceTypes.Aggregator) && !deviceTypes.Contains(DeviceTypes.BridgedNode);

    private static ushort GetParentDevice(
        NodeData node, ushort endpoint, Dictionary<ushort, IReadOnlyList<uint>> deviceTypes, Dictionary<ushort, IReadOnlyList<ushort>> partsLists)
    {
        var parent = GetParent(node, endpoint, partsLists);

        // The step limit ends a cycle that malformed parents would form.
        for (var step = 0; step < deviceTypes.Count && parent != 0 && deviceTypes.TryGetValue(parent, out var types) && IsSkipped(types); step++)
        {
            parent = GetParent(node, parent, partsLists);
        }

        return deviceTypes.ContainsKey(parent) && !IsSkipped(deviceTypes[parent]) ? parent : (ushort)0;
    }

    /// <summary>The server's parent, else the endpoint with the smallest PartsList that contains the endpoint, else 0.</summary>
    private static ushort GetParent(NodeData node, ushort endpoint, Dictionary<ushort, IReadOnlyList<ushort>> partsLists)
    {
        if (node.EndpointParents.TryGetValue(endpoint, out var parent))
        {
            return parent;
        }

        var smallest = (Endpoint: (ushort)0, Count: int.MaxValue);
        foreach (var (candidate, parts) in partsLists)
        {
            if (candidate != endpoint && parts.Count < smallest.Count && parts.Contains(endpoint))
            {
                smallest = (candidate, parts.Count);
            }
        }

        return smallest.Endpoint;
    }

    private static int GetDepth(MatterEndpointDevice device, List<MatterEndpointDevice> devices)
    {
        var depth = 0;
        var parent = device.ParentDevice;
        while (parent != 0 && depth < devices.Count)
        {
            depth++;
            parent = devices.Find(candidate => candidate.Endpoint == parent)?.ParentDevice ?? 0;
        }

        return depth;
    }

    private static IReadOnlyList<uint> ReadDeviceTypes(NodeData node, ushort endpoint)
        => node.Attributes.TryGetValue(new AttributePath(endpoint, Descriptor.Id, Descriptor.Attributes.DeviceTypeList), out var value) && !value.IsNull
            ? value.GetList(static item => Descriptor.DeviceTypeStruct.Read(item).DeviceType)
            : [];

    private static IReadOnlyList<ushort> ReadPartsList(NodeData node, ushort endpoint)
        => node.Attributes.TryGetValue(new AttributePath(endpoint, Descriptor.Id, Descriptor.Attributes.PartsList), out var value) && !value.IsNull
            ? value.GetList(static item => item.GetUInt16())
            : [];
}
