using HomeBlaze.Abstractions.Sensors;
using Namotion.Devices.Matter.Clusters;
using Namotion.Interceptor.Attributes;
using Namotion.Matter.Clusters;

namespace Namotion.Devices.Matter;

/// <summary>A Humidity Sensor.</summary>
[InterceptorSubject]
public partial class MatterHumiditySensor : MatterDevice, IHumiditySensor
{
    internal MatterHumiditySensor(MatterNode node, ushort endpoint, IReadOnlyList<uint> deviceTypes)
        : base(node, endpoint, deviceTypes)
    {
    }

    [Derived]
    public decimal? Humidity => GetCluster<RelativeHumidityMeasurementCluster>(RelativeHumidityMeasurement.Id)?.MeasuredValue is { } value
        ? MatterConversions.ToHumidity(value)
        : null;
}
