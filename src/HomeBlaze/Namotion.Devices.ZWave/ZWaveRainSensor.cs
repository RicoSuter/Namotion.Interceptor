using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Sensors;
using Namotion.Devices.ZWave.Mapping;
using Namotion.Interceptor.Attributes;
using Namotion.ZWave.CommandClasses;

namespace Namotion.Devices.ZWave;

/// <summary>
/// The rain sensor of an endpoint: the rain rate (Multilevel Sensor type 12, in mm/h also when the device reports in/h)
/// and, on an endpoint with a rain rate, the general purpose value as the total rain in mm, as rain gauges such as the
/// POPP Z-Rain report it.
/// </summary>
[InterceptorSubject]
public partial class ZWaveRainSensor : ZWaveComponent, IRainSensor, ITitleProvider, IIconProvider
{
    internal ZWaveRainSensor(ZWaveDevice device, ZWaveComponentKey key, ZWaveCommandClassId source)
        : base(device, key, source)
    {
        IsRaining = null;
        RainRate = null;
        TotalRain = null;
    }

    /// <summary>Gets whether it rains: a rain rate above 0.</summary>
    [State(IsDiscrete = true)]
    public partial bool? IsRaining { get; internal set; }

    /// <inheritdoc />
    [State]
    public partial decimal? RainRate { get; internal set; }

    /// <inheritdoc />
    [State]
    public partial decimal? TotalRain { get; internal set; }

    /// <inheritdoc />
    [Derived]
    public string? Title => FormatTitle("Rain", Endpoint);

    /// <inheritdoc />
    [Derived]
    public string IconName => "Umbrella";

    internal void ApplyRainRate(decimal millimetersPerHour, DateTimeOffset timestamp)
    {
        RainRate = millimetersPerHour;
        IsRaining = millimetersPerHour > 0m;
        LastUpdated = timestamp;
    }

    internal void ApplyTotalRain(decimal millimeters, DateTimeOffset timestamp)
    {
        TotalRain = millimeters;
        LastUpdated = timestamp;
    }
}
