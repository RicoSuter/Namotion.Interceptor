using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Sensors;
using Namotion.Devices.ZWave.Mapping;
using Namotion.Interceptor.Attributes;
using Namotion.ZWave.CommandClasses;

namespace Namotion.Devices.ZWave;

/// <summary>The relative humidity of an endpoint (Multilevel Sensor type 5 in percent), as a fraction from 0 to 1.</summary>
[InterceptorSubject]
public partial class ZWaveHumiditySensor : ZWaveComponent, IHumiditySensor, ITitleProvider, IIconProvider
{
    internal ZWaveHumiditySensor(ZWaveDevice device, ZWaveComponentKey key, ZWaveCommandClassId source)
        : base(device, key, source)
    {
        Humidity = null;
    }

    /// <inheritdoc />
    [State]
    public partial decimal? Humidity { get; internal set; }

    /// <inheritdoc />
    [Derived]
    public string? Title => FormatTitle("Humidity", Endpoint);

    /// <inheritdoc />
    [Derived]
    public string IconName => "WaterDrop";

    internal void Apply(decimal humidity, DateTimeOffset timestamp)
    {
        Humidity = humidity;
        LastUpdated = timestamp;
    }
}
