using HomeBlaze.Abstractions.Devices;

namespace Namotion.Devices.Matter;

/// <summary>
/// The base of the generated Matter event records. <see cref="DeviceEvent.DeviceId"/> is the node ID in hex and the
/// endpoint number, such as <c>0000000000000001/3</c>.
/// </summary>
public abstract record MatterEvent : DeviceEvent
{
    /// <summary>Gets the event number, which increases per node.</summary>
    public required ulong EventNumber { get; init; }

    /// <summary>Gets the priority: 0 debug, 1 info, 2 critical.</summary>
    public required byte Priority { get; init; }
}
