using HomeBlaze.Abstractions.Sensors;
using Namotion.Devices.Matter.Clusters;
using Namotion.Interceptor.Attributes;
using Namotion.Matter.Clusters;

namespace Namotion.Devices.Matter.Devices.Sensors;

/// <summary>A Temperature Sensor.</summary>
[InterceptorSubject]
public partial class MatterTemperatureSensor : MatterDevice, ITemperatureSensor
{
    internal MatterTemperatureSensor(MatterNode node, MatterDevice? parent, ushort endpoint, IReadOnlyList<uint> deviceTypes)
        : base(node, parent, endpoint, deviceTypes)
    {
    }

    [Derived]
    public decimal? Temperature => GetCluster<TemperatureMeasurementCluster>(TemperatureMeasurement.Id)?.MeasuredValue is { } value
        ? MatterConversions.ToTemperature(value)
        : null;

    [Derived]
    public override string? IconName => "DeviceThermostat";
}
