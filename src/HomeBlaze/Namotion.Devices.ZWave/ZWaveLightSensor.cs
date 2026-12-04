using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Sensors;
using Namotion.Devices.ZWave.Mapping;
using Namotion.Interceptor.Attributes;
using Namotion.ZWave.CommandClasses;

namespace Namotion.Devices.ZWave;

/// <summary>The illuminance of an endpoint in lux (Multilevel Sensor type 3, scale lux).</summary>
[InterceptorSubject]
public partial class ZWaveLightSensor : ZWaveComponent, ILightSensor, ITitleProvider, IIconProvider
{
    internal ZWaveLightSensor(ZWaveDevice device, ZWaveComponentKey key, ZWaveCommandClassId source)
        : base(device, key, source)
    {
        Illuminance = null;
    }

    /// <inheritdoc />
    [State]
    public partial decimal? Illuminance { get; internal set; }

    /// <inheritdoc />
    [Derived]
    public string? Title => FormatTitle("Illuminance", Endpoint);

    /// <inheritdoc />
    [Derived]
    public string IconName => "LightMode";

    internal void Apply(decimal illuminance, DateTimeOffset timestamp)
    {
        Illuminance = illuminance;
        LastUpdated = timestamp;
    }
}
