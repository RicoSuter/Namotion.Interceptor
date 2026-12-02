using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Sensors;
using Namotion.Devices.ZWave.Mapping;
using Namotion.Interceptor.Attributes;
using Namotion.ZWave.CommandClasses;

namespace Namotion.Devices.ZWave;

/// <summary>Whether the endpoint detects a water leak: Notification Water (leak detected), Sensor Alarm type 5 or Binary Sensor type 6.</summary>
[InterceptorSubject]
public partial class ZWaveWaterLeakSensor : ZWaveComponent, IWaterLeakSensor, ITitleProvider, IIconProvider
{
    internal ZWaveWaterLeakSensor(ZWaveDevice device, ZWaveComponentKey key, ZWaveCommandClassId source)
        : base(device, key, source)
    {
        IsLeakDetected = null;
    }

    /// <inheritdoc />
    [State(IsDiscrete = true)]
    public partial bool? IsLeakDetected { get; internal set; }

    /// <inheritdoc />
    [Derived]
    public string? Title => FormatTitle("Water leak", Endpoint);

    /// <inheritdoc />
    [Derived]
    public string IconName => "WaterDamage";

    /// <inheritdoc />
    [Derived]
    public string? IconColor => IsLeakDetected == true ? "Error" : null;

    internal void Apply(bool isLeakDetected, DateTimeOffset timestamp)
    {
        IsLeakDetected = isLeakDetected;
        LastUpdated = timestamp;
    }
}
