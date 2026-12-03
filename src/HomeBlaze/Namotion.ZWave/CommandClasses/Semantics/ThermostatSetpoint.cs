using System.Collections.Immutable;

namespace Namotion.ZWave.CommandClasses;

public sealed partial record ThermostatSetpointReport
{
    // The temperature scales of Thermostat Setpoint, as zwave-js names them.
    private static readonly ImmutableArray<ZWaveScale> Scales = [new(0, "Celsius", "°C"), new(1, "Fahrenheit", "°F")];

    /// <summary>Gets the setpoint, or null when its size is not 1 to 4 bytes.</summary>
    public decimal? SetpointValue => ZWaveNumber.Decode(Value.Span, Precision);

    /// <summary>Gets the scale with its unit, or null when the scale is unknown.</summary>
    public ZWaveScale? ScaleDefinition => ZWaveScale.Find(Scales, Scale);
}

public sealed partial record ThermostatSetpointSupportedReport
{
    // In interpretation A, bit 0 is not allocated, bits 1 and 2 are the types 1 and 2, and bits 3 to 11 the types 7 to 15,
    // as the types 3 to 6 are not defined.
    private const int FirstTypeAfterGap = 7;
    private const int TypeGap = 4;
    private const int MaximumSetpointType = 15;

    /// <summary>
    /// Gets the supported setpoint types in interpretation A of the bit mask, which the specification prescribes: bit 1
    /// Heating 1, bit 2 Cooling 1, and bits 3 to 11 Furnace to Full Power. Nodes of versions 1 and 2 may use
    /// interpretation B instead, where bit n is type n; the interview resolves this, see
    /// <see cref="ZWaveEndpoint.CapabilityReports"/>.
    /// </summary>
    public ImmutableArray<ThermostatSetpointSetpointType> GetSupportedSetpointTypes()
        => [.. ZWaveBitMask.GetSetBits(BitMask.Span, 0).Select(bit => bit < FirstTypeAfterGap - TypeGap ? bit : bit + TypeGap).Where(IsDefined).Select(type => (ThermostatSetpointSetpointType)type)];

    /// <summary>Gets the setpoint types in interpretation B of the bit mask, where bit n is type n.</summary>
    internal ImmutableArray<ThermostatSetpointSetpointType> GetSupportedSetpointTypesOfInterpretationB()
        => [.. ZWaveBitMask.GetSetBits(BitMask.Span, 0).Where(IsDefined).Select(type => (ThermostatSetpointSetpointType)type)];

    /// <summary>Gets the highest setpoint type that a version of the command class defines.</summary>
    internal static ThermostatSetpointSetpointType GetMaximumSetpointType(byte version) => version switch
    {
        1 => ThermostatSetpointSetpointType.AutoChangeover,
        2 => ThermostatSetpointSetpointType.AwayHeating,
        _ => ThermostatSetpointSetpointType.FullPower
    };

    /// <summary>Creates a report of the setpoint types in interpretation A.</summary>
    internal static ThermostatSetpointSupportedReport Create(IEnumerable<ThermostatSetpointSetpointType> setpointTypes)
    {
        var mask = new byte[2];
        foreach (var type in setpointTypes)
        {
            var bit = (int)type < FirstTypeAfterGap ? (int)type : (int)type - TypeGap;
            mask[bit >> 3] |= (byte)(1 << (bit & 7));
        }

        return new ThermostatSetpointSupportedReport { BitMask = mask };
    }

    private static bool IsDefined(int type) => type is 1 or 2 or (>= FirstTypeAfterGap and <= MaximumSetpointType);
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
