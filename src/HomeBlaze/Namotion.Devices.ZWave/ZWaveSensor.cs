using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using Namotion.Devices.ZWave.Mapping;
using Namotion.Interceptor.Attributes;
using Namotion.ZWave.CommandClasses;

namespace Namotion.Devices.ZWave;

/// <summary>
/// A measurement of an endpoint without a HomeBlaze contract: a Multilevel Sensor type or scale, a meter scale or a binary
/// sensor type (1 detected, 0 idle), with the label and unit of the Z-Wave registries.
/// </summary>
[InterceptorSubject]
public partial class ZWaveSensor : ZWaveComponent, ITitleProvider, IIconProvider
{
    internal ZWaveSensor(ZWaveDevice device, ZWaveComponentKey key, ZWaveCommandClassId source)
        : base(device, key, source)
    {
        SensorType = null;
        Value = null;
        Unit = null;
    }

    /// <summary>Gets the label of the measurement, such as "Voltage" or "Electric V".</summary>
    [State(Position = 1)]
    public partial string? SensorType { get; internal set; }

    /// <summary>Gets the last reading in <see cref="Unit"/>.</summary>
    [State(Position = 2)]
    public partial decimal? Value { get; internal set; }

    /// <summary>Gets the unit of the reading as the device reports it, such as "V", or null for a dimensionless value.</summary>
    [State(Position = 3)]
    public partial string? Unit { get; internal set; }

    /// <inheritdoc />
    [Derived]
    public string? Title => SensorType ?? Key.Name;

    /// <inheritdoc />
    [Derived]
    public string IconName => "Sensors";

    internal void Apply(string sensorType, decimal value, string? unit, DateTimeOffset timestamp)
    {
        SensorType = sensorType;
        Value = value;
        Unit = unit;
        LastUpdated = timestamp;
    }
}
