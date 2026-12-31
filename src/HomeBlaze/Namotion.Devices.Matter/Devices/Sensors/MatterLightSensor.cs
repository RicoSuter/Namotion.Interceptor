using HomeBlaze.Abstractions.Sensors;
using Namotion.Devices.Matter.Clusters;
using Namotion.Interceptor.Attributes;
using Namotion.Matter.Clusters;

namespace Namotion.Devices.Matter.Devices.Sensors;

/// <summary>A Light Sensor.</summary>
[InterceptorSubject]
public partial class MatterLightSensor : MatterDevice, ILightSensor
{
    internal MatterLightSensor(MatterNode node, MatterDevice? parent, ushort endpoint, IReadOnlyList<uint> deviceTypes)
        : base(node, parent, endpoint, deviceTypes)
    {
    }

    [Derived]
    public decimal? Illuminance => GetCluster<IlluminanceMeasurementCluster>(IlluminanceMeasurement.Id)?.MeasuredValue is { } value
        ? MatterConversions.ToIlluminance(value)
        : null;

    [Derived]
    public override string? IconName => "WbSunny";
}
