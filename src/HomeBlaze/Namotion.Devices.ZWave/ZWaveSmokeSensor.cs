using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Sensors;
using Namotion.Devices.ZWave.Mapping;
using Namotion.Interceptor.Attributes;
using Namotion.ZWave.CommandClasses;

namespace Namotion.Devices.ZWave;

/// <summary>Whether the endpoint detects smoke: Notification Smoke, Sensor Alarm type 1 or Binary Sensor type 2; test, silence and maintenance events change nothing.</summary>
[InterceptorSubject]
public partial class ZWaveSmokeSensor : ZWaveComponent, ISmokeSensor, ITitleProvider, IIconProvider
{
    internal ZWaveSmokeSensor(ZWaveDevice device, ZWaveComponentKey key, ZWaveCommandClassId source)
        : base(device, key, source)
    {
        IsSmokeDetected = null;
    }

    /// <inheritdoc />
    [State(IsDiscrete = true)]
    public partial bool? IsSmokeDetected { get; internal set; }

    /// <inheritdoc />
    [Derived]
    public string? Title => FormatTitle("Smoke", Endpoint);

    /// <inheritdoc />
    [Derived]
    public string IconName => "LocalFireDepartment";

    /// <inheritdoc />
    [Derived]
    public string? IconColor => IsSmokeDetected == true ? "Error" : null;

    internal void Apply(bool isSmokeDetected, DateTimeOffset timestamp)
    {
        IsSmokeDetected = isSmokeDetected;
        LastUpdated = timestamp;
    }
}
