using HomeBlaze.Abstractions.Sensors;
using Namotion.Devices.Matter.Clusters;
using Namotion.Devices.Matter.Devices;
using Namotion.Interceptor.Attributes;

namespace Namotion.Devices.Matter.Capabilities;

/// <summary>
/// A meter of endpoints that pass power on to loads they do not consume themselves, such as a plug or an electrical
/// sensor: the active power, positive on import, and the cumulative imported and exported energy.
/// </summary>
[InterceptorSubject]
public partial class MatterPowerMeter : MatterElectricalMeter, IPowerMeter
{
    internal MatterPowerMeter(ElectricalPowerMeasurementCluster? powerMeasurement, ElectricalEnergyMeasurementCluster? energyMeasurement)
        : base(powerMeasurement, energyMeasurement)
    {
    }

    /// <inheritdoc />
    [Derived]
    public decimal? MeasuredPower => PowerMeasurement?.ActivePower;

    /// <inheritdoc />
    [Derived]
    public decimal? TotalImportedEnergy => MatterConversions.ToWattHours(EnergyMeasurement?.CumulativeEnergyImported);

    /// <inheritdoc />
    [Derived]
    public decimal? TotalExportedEnergy => MatterConversions.ToWattHours(EnergyMeasurement?.CumulativeEnergyExported);
}
