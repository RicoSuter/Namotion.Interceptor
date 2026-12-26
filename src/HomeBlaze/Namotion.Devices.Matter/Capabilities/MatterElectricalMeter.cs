using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Sensors;
using Namotion.Devices.Matter.Clusters;
using Namotion.Interceptor.Attributes;
using Namotion.Matter.Clusters;

namespace Namotion.Devices.Matter.Capabilities;

/// <summary>
/// The electrical measurement of an endpoint, from its Electrical Power Measurement and Electrical Energy Measurement
/// clusters; a value of a cluster the endpoint does not have is null. Voltage is RmsVoltage, else Voltage, and current
/// RmsCurrent, else ActiveCurrent.
/// </summary>
[InterceptorSubject]
public abstract partial class MatterElectricalMeter : IElectricalVoltageSensor, IElectricalCurrentSensor, IElectricalFrequencySensor, ITitleProvider, IIconProvider
{
    // Kept in fields: the clusters are attached under their endpoint's Clusters, not under the meter.
    private protected readonly ElectricalPowerMeasurementCluster? PowerMeasurement;
    private protected readonly ElectricalEnergyMeasurementCluster? EnergyMeasurement;

    private protected MatterElectricalMeter(ElectricalPowerMeasurementCluster? powerMeasurement, ElectricalEnergyMeasurementCluster? energyMeasurement)
    {
        PowerMeasurement = powerMeasurement;
        EnergyMeasurement = energyMeasurement;
    }

    /// <inheritdoc />
    [Derived]
    public decimal? ElectricalVoltage => PowerMeasurement?.RmsVoltage ?? PowerMeasurement?.Voltage;

    /// <inheritdoc />
    [Derived]
    public decimal? ElectricalCurrent => PowerMeasurement?.RmsCurrent ?? PowerMeasurement?.ActiveCurrent;

    /// <inheritdoc />
    [Derived]
    public decimal? ElectricalFrequency => PowerMeasurement?.Frequency;

    /// <inheritdoc />
    [Derived]
    public string? Title => "Meter";

    /// <inheritdoc />
    [Derived]
    public string IconName => "ElectricMeter";

    /// <summary>Gets whether the meter shows exactly these clusters.</summary>
    internal bool Shows(ElectricalPowerMeasurementCluster? powerMeasurement, ElectricalEnergyMeasurementCluster? energyMeasurement)
        => ReferenceEquals(PowerMeasurement, powerMeasurement) && ReferenceEquals(EnergyMeasurement, energyMeasurement);

    /// <summary>Converts an energy measurement, whose struct field is in mWh like every struct field, to Wh.</summary>
    internal static decimal? ToWattHours(ElectricalEnergyMeasurement.EnergyMeasurementStruct? measurement)
        => measurement is null ? null : measurement.Energy / 1000m;
}
