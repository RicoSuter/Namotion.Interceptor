using System.Collections.Frozen;
using Microsoft.Extensions.Logging;
using Namotion.Devices.Matter.Runtime;
using Namotion.Matter;
using Namotion.Matter.Clusters;
using NodeData = Namotion.Matter.MatterNode;

namespace Namotion.Devices.Matter.Capabilities;

/// <summary>
/// Decides whether the meter of an endpoint measures a device's own consumption: true when one of the endpoints its
/// Power Topology names has a device type that consumes power itself.
/// </summary>
internal static class MatterMeterKind
{
    /// <summary>
    /// The device types that do not consume power themselves: load controls, which pass power on (plug-in units and
    /// mounted controls); metering and utility (electrical sensors and meters, meter reference points, tariffs and energy
    /// management); sources that can feed power in (power sources, solar power, battery storage); and infrastructure
    /// (root node, aggregator, bridged node, OTA requestor, secondary network interface). Every other type consumes.
    /// </summary>
    internal static readonly FrozenSet<uint> NonConsumingDeviceTypes = new uint[]
    {
        DeviceTypes.OnOffPlugInUnit, DeviceTypes.DimmablePlugInUnit, DeviceTypes.MountedOnOffControl, DeviceTypes.MountedDimmableLoadControl,
        DeviceTypes.ElectricalSensor, DeviceTypes.ElectricalMeter, DeviceTypes.ElectricalUtilityMeter, DeviceTypes.MeterReferencePoint,
        DeviceTypes.ElectricalEnergyTariff, DeviceTypes.DeviceEnergyManagement,
        DeviceTypes.PowerSource, DeviceTypes.SolarPower, DeviceTypes.BatteryStorage,
        DeviceTypes.RootNode, DeviceTypes.Aggregator, DeviceTypes.BridgedNode, DeviceTypes.OtaRequestor, DeviceTypes.SecondaryNetworkInterface
    }.ToFrozenSet();

    /// <summary>
    /// Gets whether one of the endpoints the meter of an endpoint measures has a device type outside
    /// <see cref="NonConsumingDeviceTypes"/>, also one a manufacturer defines. A value that cannot be read is logged and
    /// read as absent.
    /// </summary>
    /// <param name="node">The node's snapshot.</param>
    /// <param name="endpoint">The endpoint of the meter.</param>
    /// <param name="endpoints">Every endpoint of the node.</param>
    /// <param name="logger">Logs the values that cannot be read.</param>
    public static bool IsPowerSensor(NodeData node, ushort endpoint, IEnumerable<ushort> endpoints, ILogger logger)
        => GetMeasuredEndpoints(node, endpoint, endpoints, logger).Any(measured => HasConsumingDeviceType(node, measured, logger));

    /// <summary>
    /// Gets the endpoints that the measurements of an endpoint apply to, by its Power Topology: every endpoint of the node
    /// (NODE), the endpoint and its descendants (TREE), or AvailableEndpoints (SET); without one of these, or while
    /// AvailableEndpoints is not reported or cannot be read, the endpoint itself.
    /// </summary>
    private static IEnumerable<ushort> GetMeasuredEndpoints(NodeData node, ushort endpoint, IEnumerable<ushort> endpoints, ILogger logger)
    {
        var topology = MatterEndpointTree.ReadFeatureMap(node, endpoint, PowerTopology.Id, logger) ?? 0;
        if ((topology & (uint)PowerTopology.Feature.NodeTopology) != 0)
        {
            return endpoints;
        }

        if ((topology & (uint)PowerTopology.Feature.TreeTopology) != 0)
        {
            return endpoints.Where(candidate => IsSelfOrDescendant(node, candidate, endpoint));
        }

        return (topology & (uint)PowerTopology.Feature.SetTopology) != 0
            ? ReadAvailableEndpoints(node, endpoint, logger) ?? [endpoint]
            : [endpoint];
    }

    /// <summary>
    /// Gets AvailableEndpoints, or null while it is not reported or cannot be read. Not ActiveEndpoints: the endpoints a
    /// meter can measure are fixed, those it measures now are not.
    /// </summary>
    private static IReadOnlyList<ushort>? ReadAvailableEndpoints(NodeData node, ushort endpoint, ILogger logger)
    {
        if (!node.Attributes.TryGetValue(new AttributePath(endpoint, PowerTopology.Id, PowerTopology.Attributes.AvailableEndpoints), out var value) || value.IsNull)
        {
            return null;
        }

        try
        {
            return value.GetList(static item => item.GetUInt16());
        }
        catch (Exception exception) when (exception is FormatException or InvalidOperationException)
        {
            logger.LogWarning(exception, "Ignored the AvailableEndpoints of Power Topology on endpoint {Endpoint} of Matter node {NodeId}.", endpoint, node.NodeId);
            return null;
        }
    }

    /// <summary>
    /// Gets whether an endpoint has a consuming device type. The reconciler has read the device types of every endpoint
    /// but 0 before, so only those of endpoint 0 can fail here.
    /// </summary>
    private static bool HasConsumingDeviceType(NodeData node, ushort endpoint, ILogger logger)
    {
        try
        {
            return MatterEndpointTree.ReadDeviceTypes(node, endpoint).Any(type => !NonConsumingDeviceTypes.Contains(type));
        }
        catch (Exception exception) when (exception is FormatException or InvalidOperationException)
        {
            logger.LogWarning(exception, "Ignored the device types of endpoint {Endpoint} of Matter node {NodeId}.", endpoint, node.NodeId);
            return false;
        }
    }

    /// <summary>Gets whether a chain of endpoint parents leads from the candidate to the endpoint; the reconciler has refused cycles before.</summary>
    private static bool IsSelfOrDescendant(NodeData node, ushort candidate, ushort endpoint)
    {
        var current = candidate;
        while (current != endpoint)
        {
            if (current == 0 || !node.EndpointParents.TryGetValue(current, out var parent))
            {
                return false;
            }

            current = parent;
        }

        return true;
    }
}
