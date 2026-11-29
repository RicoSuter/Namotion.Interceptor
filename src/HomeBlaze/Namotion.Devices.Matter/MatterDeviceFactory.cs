namespace Namotion.Devices.Matter;

/// <summary>Creates the device subject of an endpoint by its device types.</summary>
internal static class MatterDeviceFactory
{
    /// <summary>Creates the device of an endpoint.</summary>
    public static MatterDevice Create(MatterNode node, ushort endpoint, IReadOnlyList<uint> deviceTypes) => new(node, endpoint, deviceTypes);
}
