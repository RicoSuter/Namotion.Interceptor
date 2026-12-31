using HomeBlaze.Abstractions.Sensors;
using Namotion.Devices.Matter.Clusters;
using Namotion.Interceptor.Attributes;
using Namotion.Matter.Clusters;

namespace Namotion.Devices.Matter.Devices.Sensors;

/// <summary>An Occupancy Sensor.</summary>
[InterceptorSubject]
public partial class MatterOccupancySensor : MatterDevice, IPresenceSensor
{
    internal MatterOccupancySensor(MatterNode node, MatterDevice? parent, ushort endpoint, IReadOnlyList<uint> deviceTypes)
        : base(node, parent, endpoint, deviceTypes)
    {
    }

    [Derived]
    public bool? IsPresent => GetCluster<OccupancySensingCluster>(OccupancySensing.Id)?.Occupancy is { } occupancy
        ? MatterConversions.ToIsPresent(occupancy)
        : null;

    [Derived]
    public override string? IconName => "DirectionsRun";
}
