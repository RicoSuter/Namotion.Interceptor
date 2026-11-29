using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Sensors;
using Namotion.Devices.ZWave.Mapping;
using Namotion.Interceptor.Attributes;
using Namotion.ZWave.CommandClasses;

namespace Namotion.Devices.ZWave;

/// <summary>
/// The electric meter of an endpoint: W is the measured power, the last imported W minus the last exported W (negative
/// when the endpoint only exports), and kWh the imported or exported energy in Wh. The meter's other scales are generic
/// entries of the device's sensors.
/// </summary>
[InterceptorSubject]
public partial class ZWaveMeter : ZWaveComponent, IPowerMeter, ITitleProvider, IIconProvider
{
    // Written and read only on the dispatch loop: a meter that reports both directions sends them in separate reports.
    private decimal? _importedPower;
    private decimal? _exportedPower;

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
            case ZWaveMeterTarget.Power when rateType == MeterReportRateType.Export:
                _exportedPower = value;
                MeasuredPower = (_importedPower ?? 0m) - value;
                break;
            case ZWaveMeterTarget.Power:
                _importedPower = value;
                MeasuredPower = value - (_exportedPower ?? 0m);
                break;
        }

        LastUpdated = timestamp;
    }
}
