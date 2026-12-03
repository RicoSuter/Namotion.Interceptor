using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using Namotion.Devices.ZWave.Mapping;
using Namotion.Interceptor.Attributes;
using Namotion.ZWave.CommandClasses;

namespace Namotion.Devices.ZWave;

/// <summary>
/// A reading of an endpoint without a HomeBlaze contract, read only: a Multilevel Sensor type or scale, a meter scale or a
/// binary sensor type (1 detected, 0 idle) with the label and unit of the Z-Wave registries, or a value of a report that
/// no typed component maps, such as a thermostat setpoint or mode, with its zwave.xml label.
/// </summary>
[InterceptorSubject]
public partial class ZWaveValue : ZWaveComponent, ITitleProvider, IIconProvider
{
    internal ZWaveValue(ZWaveDevice device, ZWaveComponentKey key, ZWaveCommandClassId source)
        : base(device, key, source)
    {
        Label = null;
        Value = null;
        Text = null;
        Unit = null;
    }

    /// <summary>Gets the label of the value, such as "Voltage", "Electric V" or "Thermostat Setpoint Heating 1".</summary>
    [State(Position = 1)]
    public partial string? Label { get; internal set; }

    /// <summary>Gets the last reading in <see cref="Unit"/>.</summary>
    [State(Position = 2)]
    public partial decimal? Value { get; internal set; }

    /// <summary>Gets the label of the reading when the device reports a named value, such as "Heat", or null.</summary>
    [State(Position = 3)]
    public partial string? Text { get; internal set; }

    /// <summary>Gets the unit of the reading as the device reports it, such as "V", or null for a dimensionless or unknown unit.</summary>
    [State(Position = 4)]
    public partial string? Unit { get; internal set; }

    /// <inheritdoc />
    [Derived]
    public string? Title => Label ?? Key.Name;

    /// <inheritdoc />
    [Derived]
    public string IconName => Source is ZWaveCommandClassId.SensorMultilevel or ZWaveCommandClassId.Meter or ZWaveCommandClassId.SensorBinary ? "Sensors" : "Tune";

    /// <summary>Gets the report value that created the entry, or null for an entry of a Multilevel Sensor, Meter or Binary Sensor reading.</summary>
    internal ZWaveValueOrigin? Origin { get; set; }

    internal void Apply(string label, decimal? value, string? text, string? unit, DateTimeOffset timestamp)
    {
        Label = label;
        Value = value;
        Text = text;
        Unit = unit;
        LastUpdated = timestamp;
    }
}
