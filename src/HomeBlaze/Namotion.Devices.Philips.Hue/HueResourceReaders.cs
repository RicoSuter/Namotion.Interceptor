using HueApi.Models;
using HueApi.Models.Sensors;

namespace Namotion.Devices.Philips.Hue;

/// <summary>
/// The readers of the resource types a bridge poll reads.
/// </summary>
internal sealed class HueResourceReaders(TimeProvider timeProvider)
{
    public HueResourceReader<ZigbeeConnectivity> ZigbeeConnectivity { get; } = new("zigbee_connectivity", timeProvider);

    public HueResourceReader<DevicePower> DevicePower { get; } = new("device_power", timeProvider);

    public HueResourceReader<Device> Device { get; } = new("device", timeProvider);

    public HueResourceReader<Room> Room { get; } = new("room", timeProvider);

    public HueResourceReader<Zone> Zone { get; } = new("zone", timeProvider);

    public HueResourceReader<Light> Light { get; } = new("light", timeProvider);

    public HueResourceReader<ButtonResource> Button { get; } = new("button", timeProvider);

    public HueResourceReader<MotionResource> Motion { get; } = new("motion", timeProvider);

    public HueResourceReader<GroupedLight> GroupedLight { get; } = new("grouped_light", timeProvider);

    public HueResourceReader<TemperatureResource> Temperature { get; } = new("temperature", timeProvider);

    public HueResourceReader<LightLevelResource> LightLevel { get; } = new("light_level", timeProvider);
}
