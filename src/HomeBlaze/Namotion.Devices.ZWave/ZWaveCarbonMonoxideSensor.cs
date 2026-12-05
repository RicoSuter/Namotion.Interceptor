using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Sensors;
using Namotion.Devices.ZWave.Mapping;
using Namotion.Interceptor.Attributes;
using Namotion.ZWave.CommandClasses;

namespace Namotion.Devices.ZWave;

/// <summary>Whether the endpoint detects carbon monoxide: Notification CO, Sensor Alarm type 2 or Binary Sensor type 3; test and maintenance events change nothing.</summary>
[InterceptorSubject]
public partial class ZWaveCarbonMonoxideSensor : ZWaveComponent, ICarbonMonoxideSensor, ITitleProvider, IIconProvider
{
    internal ZWaveCarbonMonoxideSensor(ZWaveDevice device, ZWaveComponentKey key, ZWaveCommandClassId source)
        : base(device, key, source)
    {
        IsCarbonMonoxideDetected = null;
    }

    /// <inheritdoc />
    [State(IsDiscrete = true)]
    public partial bool? IsCarbonMonoxideDetected { get; internal set; }

    /// <inheritdoc />
    [Derived]
    public string? Title => FormatTitle("Carbon monoxide", Endpoint);

    /// <inheritdoc />
    [Derived]
    public string IconName => "Sensors";

    /// <inheritdoc />
    [Derived]
    public string? IconColor => IsCarbonMonoxideDetected == true ? "Error" : null;

    internal void Apply(bool isDetected, DateTimeOffset timestamp)
    {
        IsCarbonMonoxideDetected = isDetected;
        LastUpdated = timestamp;
    }
}
