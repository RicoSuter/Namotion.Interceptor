using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Sensors;
using Namotion.Devices.ZWave.Mapping;
using Namotion.Interceptor.Attributes;
using Namotion.ZWave.CommandClasses;

namespace Namotion.Devices.ZWave;

/// <summary>The CO₂ level of an endpoint in ppm (Multilevel Sensor type 17).</summary>
[InterceptorSubject]
public partial class ZWaveCarbonDioxideSensor : ZWaveComponent, ICarbonDioxideSensor, ITitleProvider, IIconProvider
{
    internal ZWaveCarbonDioxideSensor(ZWaveDevice device, ZWaveComponentKey key, ZWaveCommandClassId source)
        : base(device, key, source)
    {
        CarbonDioxide = null;
    }

    /// <inheritdoc />
    [State]
    public partial decimal? CarbonDioxide { get; internal set; }

    /// <inheritdoc />
    [Derived]
    public string? Title => FormatTitle("Carbon dioxide", Endpoint);

    /// <inheritdoc />
    [Derived]
    public string IconName => "Co2";

    internal void Apply(decimal carbonDioxide, DateTimeOffset timestamp)
    {
        CarbonDioxide = carbonDioxide;
        LastUpdated = timestamp;
    }
}
