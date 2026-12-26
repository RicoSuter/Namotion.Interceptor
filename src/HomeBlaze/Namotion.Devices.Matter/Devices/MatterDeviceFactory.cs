using Microsoft.Extensions.Logging;
using Namotion.Devices.Matter.Devices.Lights;
using Namotion.Devices.Matter.Devices.Sensors;
using Namotion.Devices.Matter.Runtime;
using Namotion.Matter.Clusters;
using NodeData = Namotion.Matter.MatterNode;

namespace Namotion.Devices.Matter.Devices;

/// <summary>Creates the device subject of an endpoint by its device types.</summary>
internal static class MatterDeviceFactory
{
    // The priority order for an endpoint that declares several device types: the first rule whose type it declares wins.
    private static readonly (uint DeviceType, Func<MatterNode, MatterDevice?, ushort, IReadOnlyList<uint>, MatterDevice> Create)[] Rules =
    [
        (DeviceTypes.ExtendedColorLight, static (node, parent, endpoint, types) => new MatterExtendedColorLight(node, parent, endpoint, types)),
        (DeviceTypes.ColorTemperatureLight, static (node, parent, endpoint, types) => new MatterColorTemperatureLight(node, parent, endpoint, types)),
        (DeviceTypes.DimmableLight, static (node, parent, endpoint, types) => new MatterDimmableLight(node, parent, endpoint, types)),
        (DeviceTypes.OnOffLight, static (node, parent, endpoint, types) => new MatterOnOffLight(node, parent, endpoint, types)),
        (DeviceTypes.OnOffPlugInUnit, static (node, parent, endpoint, types) => new MatterPlug(node, parent, endpoint, types)),
        (DeviceTypes.Thermostat, static (node, parent, endpoint, types) => new MatterThermostat(node, parent, endpoint, types)),
        (DeviceTypes.ContactSensor, static (node, parent, endpoint, types) => new MatterContactSensor(node, parent, endpoint, types)),
        (DeviceTypes.OccupancySensor, static (node, parent, endpoint, types) => new MatterOccupancySensor(node, parent, endpoint, types)),
        (DeviceTypes.TemperatureSensor, static (node, parent, endpoint, types) => new MatterTemperatureSensor(node, parent, endpoint, types)),
        (DeviceTypes.HumiditySensor, static (node, parent, endpoint, types) => new MatterHumiditySensor(node, parent, endpoint, types)),
        (DeviceTypes.LightSensor, static (node, parent, endpoint, types) => new MatterLightSensor(node, parent, endpoint, types))
    ];

    /// <summary>Creates the device class of the first matching rule, else a <see cref="MatterButton"/> or a <see cref="MatterDevice"/>.</summary>
    public static MatterDevice Create(MatterNode node, MatterDevice? parent, ushort endpoint, IReadOnlyList<uint> deviceTypes, NodeData nodeData, ILogger logger)
    {
        foreach (var (deviceType, create) in Rules)
        {
            if (deviceTypes.Contains(deviceType))
            {
                return create(node, parent, endpoint, deviceTypes);
            }
        }

        return deviceTypes.Contains(DeviceTypes.GenericSwitch) && IsMomentarySwitch(nodeData, endpoint, logger)
            ? new MatterButton(node, parent, endpoint, deviceTypes)
            : new MatterDevice(node, parent, endpoint, deviceTypes);
    }

    /// <summary>A latching switch, or one whose FeatureMap is not reported or cannot be read, stays a <see cref="MatterDevice"/>.</summary>
    private static bool IsMomentarySwitch(NodeData nodeData, ushort endpoint, ILogger logger)
        => ((MatterEndpointTree.ReadFeatureMap(nodeData, endpoint, Switch.Id, logger) ?? 0) & (uint)Switch.Feature.MomentarySwitch) != 0;
}
