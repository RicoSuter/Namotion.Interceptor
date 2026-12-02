using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Sensors;
using DoorStateValue = HomeBlaze.Abstractions.Sensors.DoorState;
using Namotion.Devices.ZWave.Mapping;
using Namotion.Interceptor.Attributes;
using Namotion.ZWave.CommandClasses;

namespace Namotion.Devices.ZWave;

/// <summary>The door or window state of an endpoint: Notification Access Control (window/door open and closed) or Binary Sensor type 10 (detected is open).</summary>
[InterceptorSubject]
public partial class ZWaveDoorSensor : ZWaveComponent, IDoorSensor, ITitleProvider, IIconProvider
{
    internal ZWaveDoorSensor(ZWaveDevice device, ZWaveComponentKey key, ZWaveCommandClassId source)
        : base(device, key, source)
    {
        DoorState = null;
    }

    /// <inheritdoc />
    [State(IsDiscrete = true)]
    public partial DoorState? DoorState { get; internal set; }

    /// <inheritdoc />
    [Derived]
    public string? Title => FormatTitle("Door", Endpoint);

    /// <inheritdoc />
    [Derived]
    public string IconName => "DoorFront";

    /// <inheritdoc />
    [Derived]
    public string? IconColor => DoorState == DoorStateValue.Open ? "Warning" : null;

    internal void Apply(DoorState doorState, DateTimeOffset timestamp)
    {
        DoorState = doorState;
        LastUpdated = timestamp;
    }
}
