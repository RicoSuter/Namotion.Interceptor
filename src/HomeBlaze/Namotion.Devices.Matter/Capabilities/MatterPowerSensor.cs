using HomeBlaze.Abstractions.Sensors;
using Namotion.Devices.Matter.Clusters;
using Namotion.Devices.Matter.Devices;
using Namotion.Interceptor.Attributes;

namespace Namotion.Devices.Matter.Capabilities;

/// <summary>
/// A meter of endpoints of which at least one consumes power itself, such as a light: the active power and the
/// cumulative imported energy as the device's consumption.
/// </summary>
[InterceptorSubject]
public partial class MatterPowerSensor : MatterElectricalMeter, IPowerSensor
{
    internal MatterPowerSensor(ElectricalPowerMeasurementCluster? powerMeasurement, ElectricalEnergyMeasurementCluster? energyMeasurement)
        : base(powerMeasurement, energyMeasurement)
    {
    }

    /// <inheritdoc />
    [Derived]
    public decimal? Power => PowerMeasurement?.ActivePower;

    /// <inheritdoc />
    [Derived]
    public decimal? TotalConsumedEnergy => MatterConversions.ToWattHours(EnergyMeasurement?.CumulativeEnergyImported);
}
