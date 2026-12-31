using HomeBlaze.Abstractions.Sensors;
using Namotion.Devices.Matter.Clusters;
using Namotion.Interceptor.Attributes;
using Namotion.Matter.Clusters;

namespace Namotion.Devices.Matter.Devices.Sensors;

/// <summary>A Contact Sensor, shown as a door sensor: in contact is closed.</summary>
[InterceptorSubject]
public partial class MatterContactSensor : MatterDevice, IDoorSensor
{
    internal MatterContactSensor(MatterNode node, MatterDevice? parent, ushort endpoint, IReadOnlyList<uint> deviceTypes)
        : base(node, parent, endpoint, deviceTypes)
    {
    }

    [Derived]
    public DoorState? DoorState => GetCluster<BooleanStateCluster>(BooleanState.Id)?.StateValue is { } stateValue
        ? MatterConversions.ToDoorState(stateValue)
        : null;

    [Derived]
    public override string? IconName => "SensorDoor";
}
