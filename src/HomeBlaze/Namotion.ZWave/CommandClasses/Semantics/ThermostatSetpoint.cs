namespace Namotion.ZWave.CommandClasses;

public sealed partial record ThermostatSetpointReport
{
    /// <summary>Gets the setpoint, or null when its size is not 1 to 4 bytes.</summary>
    public decimal? SetpointValue => ZWaveNumber.Decode(Value.Span, Precision);
}

public sealed partial record ThermostatSetpointSet
{
    private const byte MaximumScale = 3;

    /// <summary>
    /// Creates a set with the value encoded at the smallest precision and size.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value does not fit 4 bytes, or the scale is above 3.</exception>
    public static ThermostatSetpointSet Create(ThermostatSetpointSetpointType setpointType, decimal value, byte scale)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(scale, MaximumScale);
        var bytes = ZWaveNumber.Encode(value, out var precision);
        return new ThermostatSetpointSet { SetpointType = setpointType, Scale = scale, Precision = precision, Value = bytes };
    }
}
