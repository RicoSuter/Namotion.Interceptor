using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Sensors;
using Namotion.Devices.ZWave.Mapping;
using Namotion.Interceptor.Attributes;
using Namotion.ZWave.CommandClasses;

namespace Namotion.Devices.ZWave;

/// <summary>
/// The electric meter of an endpoint: W is the measured power (negative for the Export rate type) and kWh the imported or
/// exported energy in Wh. The meter's other scales are generic entries of the device's sensors.
/// </summary>
[InterceptorSubject]
public partial class ZWaveMeter : ZWaveComponent, IPowerMeter, ITitleProvider, IIconProvider
{
    internal ZWaveMeter(ZWaveDevice device, ZWaveComponentKey key, ZWaveCommandClassId source)
        : base(device, key, source)
    {
        MeasuredPower = null;
        TotalImportedEnergy = null;
        TotalExportedEnergy = null;
    }

    /// <inheritdoc />
    [State]
    public partial decimal? MeasuredPower { get; internal set; }

    /// <inheritdoc />
    [State]
    public partial decimal? TotalImportedEnergy { get; internal set; }

    /// <inheritdoc />
    [State]
    public partial decimal? TotalExportedEnergy { get; internal set; }

    /// <inheritdoc />
    [Derived]
    public string? Title => FormatTitle("Meter", Endpoint);

    /// <inheritdoc />
    [Derived]
    public string IconName => "ElectricMeter";

    internal void Apply(ZWaveMeterTarget target, MeterReportRateType rateType, decimal value, DateTimeOffset timestamp)
    {
        switch (target)
        {
            case ZWaveMeterTarget.Energy when rateType == MeterReportRateType.Export:
                TotalExportedEnergy = ZWaveValueConversion.KilowattHoursToWattHours(value);
                break;
            case ZWaveMeterTarget.Energy:
                TotalImportedEnergy = ZWaveValueConversion.KilowattHoursToWattHours(value);
                break;
            case ZWaveMeterTarget.Power:
                MeasuredPower = rateType == MeterReportRateType.Export ? -value : value;
                break;
        }

        LastUpdated = timestamp;
    }
}
