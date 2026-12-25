using HomeBlaze.Abstractions.Sensors;
using Namotion.Devices.Matter.Clusters;
using Namotion.Interceptor.Attributes;
using Namotion.Matter.Clusters;

namespace Namotion.Devices.Matter.Devices.Sensors;

/// <summary>A Humidity Sensor.</summary>
[InterceptorSubject]
public partial class MatterHumiditySensor : MatterDevice, IHumiditySensor
{
    internal MatterHumiditySensor(MatterNode node, MatterDevice? parent, ushort endpoint, IReadOnlyList<uint> deviceTypes)
        : base(node, parent, endpoint, deviceTypes)
    {
    }

    [Derived]
    public decimal? Humidity => GetCluster<RelativeHumidityMeasurementCluster>(RelativeHumidityMeasurement.Id)?.MeasuredValue is { } value
        ? MatterConversions.ToHumidity(value)
        : null;

    [Derived]
    public override string? IconName => "WaterDrop";
}
