using Namotion.Matter;
using Namotion.Matter.Clusters;

namespace Namotion.Devices.Matter;

/// <summary>Creates the device subject of an endpoint by its device types.</summary>
internal static class MatterDeviceFactory
{
    private delegate MatterDevice CreateDevice(MatterNode node, ushort endpoint, IReadOnlyList<uint> deviceTypes);

    // The priority order for an endpoint that declares several device types: the first rule with a matching type wins.
    private static readonly (uint[] DeviceTypes, CreateDevice Create)[] Rules =
    [
        ([DeviceTypes.ExtendedColorLight, DeviceTypes.ColorTemperatureLight, DeviceTypes.DimmableLight, DeviceTypes.OnOffLight],
            static (node, endpoint, types) => new MatterLight(node, endpoint, types)),
        ([DeviceTypes.OnOffPlugInUnit], static (node, endpoint, types) => new MatterPlug(node, endpoint, types)),
        ([DeviceTypes.ContactSensor], static (node, endpoint, types) => new MatterContactSensor(node, endpoint, types)),
        ([DeviceTypes.OccupancySensor], static (node, endpoint, types) => new MatterOccupancySensor(node, endpoint, types)),
        ([DeviceTypes.TemperatureSensor], static (node, endpoint, types) => new MatterTemperatureSensor(node, endpoint, types)),
        ([DeviceTypes.HumiditySensor], static (node, endpoint, types) => new MatterHumiditySensor(node, endpoint, types)),
        ([DeviceTypes.LightSensor], static (node, endpoint, types) => new MatterLightSensor(node, endpoint, types))
    ];

    /// <summary>Creates the device class of the first matching rule, else a <see cref="MatterButton"/> or a <see cref="MatterDevice"/>.</summary>
    public static MatterDevice Create(MatterNode node, ushort endpoint, IReadOnlyList<uint> deviceTypes, IReadOnlyDictionary<AttributePath, MatterValue> attributes)
    {
        foreach (var (types, create) in Rules)
        {
            if (deviceTypes.Any(types.Contains))
            {
                return create(node, endpoint, deviceTypes);
            }
        }

        return deviceTypes.Contains(DeviceTypes.GenericSwitch) && IsMomentarySwitch(endpoint, attributes)
            ? new MatterButton(node, endpoint, deviceTypes)
            : new MatterDevice(node, endpoint, deviceTypes);
    }

    /// <summary>A latching switch, or one whose FeatureMap is not reported, stays a <see cref="MatterDevice"/>.</summary>
    private static bool IsMomentarySwitch(ushort endpoint, IReadOnlyDictionary<AttributePath, MatterValue> attributes)
        => attributes.TryGetValue(new AttributePath(endpoint, Switch.Id, Globals.Attributes.FeatureMap), out var featureMap) &&
           featureMap.Kind == MatterValueKind.Number &&
           (featureMap.GetUInt32() & (uint)Switch.Feature.MomentarySwitch) != 0;
}
