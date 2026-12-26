using Microsoft.Extensions.Logging;
using Namotion.Devices.Matter.Clusters;
using Namotion.Devices.Matter.Runtime;
using Namotion.Matter.Clusters;
using NodeData = Namotion.Matter.MatterNode;

namespace Namotion.Devices.Matter.Capabilities;

/// <summary>
/// Sets the battery and the meter of the node and of each device from the clusters of their own endpoint: endpoint 0
/// for the node. An endpoint that is not a device, such as a skipped aggregator, has no cluster subjects and so none.
/// </summary>
internal static class MatterCapabilityReconciler
{
    /// <summary>
    /// Sets the battery and meter of the node and of every device and part; one whose clusters and kind are unchanged is
    /// kept. Called once the clusters are attached, so a new child attaches with the values it derives from them. It runs
    /// after the tree changed, so it throws for no value of the snapshot: a value it cannot read is logged and read as absent.
    /// </summary>
    /// <param name="subject">The node subject.</param>
    /// <param name="devices">Every device and part by endpoint.</param>
    /// <param name="node">The node's snapshot.</param>
    /// <param name="endpoints">Every endpoint of the node.</param>
    /// <param name="logger">Logs the values that cannot be read.</param>
    public static void Reconcile(MatterNode subject, IReadOnlyDictionary<ushort, MatterDevice> devices, NodeData node, IEnumerable<ushort> endpoints, ILogger logger)
    {
        subject.Battery = GetBattery(subject.Battery, subject.Clusters, 0, node, logger);
        subject.Meter = GetMeter(subject.Meter, subject.Clusters, 0, node, endpoints, logger);
        foreach (var (endpoint, device) in devices)
        {
            device.Battery = GetBattery(device.Battery, device.Clusters, endpoint, node, logger);
            device.Meter = GetMeter(device.Meter, device.Clusters, endpoint, node, endpoints, logger);
        }
    }

    /// <summary>
    /// Gets a battery for a Power Source cluster whose FeatureMap has the Battery feature, else null; the FeatureMap comes
    /// from the snapshot, so a battery stays while the device is unavailable.
    /// </summary>
    private static MatterBattery? GetBattery(MatterBattery? existing, Dictionary<uint, MatterCluster> clusters, ushort endpoint, NodeData node, ILogger logger)
    {
        if (clusters.GetValueOrDefault(PowerSource.Id) is not PowerSourceCluster cluster ||
            ((MatterEndpointTree.ReadFeatureMap(node, endpoint, PowerSource.Id, logger) ?? 0) & (uint)PowerSource.Feature.Battery) == 0)
        {
            return null;
        }

        return existing is not null && existing.Shows(cluster) ? existing : new MatterBattery(cluster);
    }

    /// <summary>Gets a meter for the Electrical Power and Energy Measurement clusters, of the kind <see cref="MatterMeterKind"/> decides, or null when the endpoint has neither.</summary>
    private static MatterElectricalMeter? GetMeter(
        MatterElectricalMeter? existing, Dictionary<uint, MatterCluster> clusters, ushort endpoint, NodeData node, IEnumerable<ushort> endpoints, ILogger logger)
    {
        var power = clusters.GetValueOrDefault(ElectricalPowerMeasurement.Id) as ElectricalPowerMeasurementCluster;
        var energy = clusters.GetValueOrDefault(ElectricalEnergyMeasurement.Id) as ElectricalEnergyMeasurementCluster;
        if (power is null && energy is null)
        {
            return null;
        }

        var isPowerSensor = MatterMeterKind.IsPowerSensor(node, endpoint, endpoints, logger);
        if (existing is not null && (existing is MatterPowerSensor) == isPowerSensor && existing.Shows(power, energy))
        {
            return existing;
        }

        return isPowerSensor ? new MatterPowerSensor(power, energy) : new MatterPowerMeter(power, energy);
    }
}
