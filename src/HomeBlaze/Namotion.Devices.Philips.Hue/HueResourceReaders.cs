using HueApi.Models;
using HueApi.Models.Sensors;

namespace Namotion.Devices.Philips.Hue;

/// <summary>
/// The readers of the resource types a bridge poll reads.
/// </summary>
internal sealed class HueResourceReaders
{
    public HueResourceReader<ZigbeeConnectivity> ZigbeeConnectivity { get; } = new("zigbee_connectivity");

    public HueResourceReader<DevicePower> DevicePower { get; } = new("device_power");

    public HueResourceReader<Device> Device { get; } = new("device");

    public HueResourceReader<Room> Room { get; } = new("room");

    public HueResourceReader<Zone> Zone { get; } = new("zone");

    public HueResourceReader<Light> Light { get; } = new("light");

    public HueResourceReader<ButtonResource> Button { get; } = new("button");

    public HueResourceReader<MotionResource> Motion { get; } = new("motion");

    public HueResourceReader<GroupedLight> GroupedLight { get; } = new("grouped_light");

    public HueResourceReader<TemperatureResource> Temperature { get; } = new("temperature");

    public HueResourceReader<LightLevelResource> LightLevel { get; } = new("light_level");
}
