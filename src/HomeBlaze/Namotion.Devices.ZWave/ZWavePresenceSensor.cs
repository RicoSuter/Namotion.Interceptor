using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Sensors;
using Namotion.Devices.ZWave.Mapping;
using Namotion.Interceptor.Attributes;
using Namotion.ZWave.CommandClasses;

namespace Namotion.Devices.ZWave;

/// <summary>Whether the endpoint detects motion: Notification Home Security (motion detection) or Binary Sensor type 12.</summary>
[InterceptorSubject]
public partial class ZWavePresenceSensor : ZWaveComponent, IPresenceSensor, ITitleProvider, IIconProvider
{
    internal ZWavePresenceSensor(ZWaveDevice device, ZWaveComponentKey key, ZWaveCommandClassId source)
        : base(device, key, source)
    {
        IsPresent = null;
    }

    /// <inheritdoc />
    [State(IsDiscrete = true)]
    public partial bool? IsPresent { get; internal set; }

    /// <inheritdoc />
    [Derived]
    public string? Title => FormatTitle("Presence", Endpoint);

    /// <inheritdoc />
    [Derived]
    public string IconName => "DirectionsWalk";

    /// <inheritdoc />
    [Derived]
    public string? IconColor => IsPresent == true ? "Warning" : null;

    internal void Apply(bool isPresent, DateTimeOffset timestamp)
    {
        IsPresent = isPresent;
        LastUpdated = timestamp;
    }
}
