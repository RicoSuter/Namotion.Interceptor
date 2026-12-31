namespace Namotion.Devices.Matter.Runtime;

/// <summary>An endpoint other than 0 that becomes a device.</summary>
/// <param name="Endpoint">The endpoint number.</param>
/// <param name="ParentDevice">The endpoint of the device whose part it is, or 0 for a top-level device.</param>
/// <param name="DeviceTypes">The device type IDs from the endpoint's Descriptor cluster.</param>
internal sealed record MatterEndpointDevice(ushort Endpoint, ushort ParentDevice, IReadOnlyList<uint> DeviceTypes);
