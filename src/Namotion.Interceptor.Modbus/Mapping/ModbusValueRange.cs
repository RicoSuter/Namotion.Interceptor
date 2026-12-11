using Namotion.Interceptor.Modbus.Attributes;

namespace Namotion.Interceptor.Modbus.Mapping;

/// <summary>
/// The inclusive valid range of a mapping in property value units, from <see cref="ModbusRegisterAttribute.Minimum"/>
/// and <see cref="ModbusRegisterAttribute.Maximum"/>, with the bounds precomputed for each compared value type.
/// </summary>
internal readonly struct ModbusValueRange
{
    // Beyond every integer data type (long.MinValue to ulong.MaxValue), so clamping keeps every comparison exact.
    private const double IntegerBoundLimit = 2e19;

    private readonly double _minimum;
    private readonly double _maximum;
    private readonly float _singleMinimum;
    private readonly float _singleMaximum;
    private readonly decimal _decimalMinimum;
    private readonly decimal _decimalMaximum;
    private readonly Int128 _integerMinimum;
    private readonly Int128 _integerMaximum;

    public ModbusValueRange(ModbusRegisterAttribute attribute)
    {
        IsBounded = HasBounds(attribute);
        _minimum = double.IsNaN(attribute.Minimum) ? double.NegativeInfinity : attribute.Minimum;
        _maximum = double.IsNaN(attribute.Maximum) ? double.PositiveInfinity : attribute.Maximum;
        _singleMinimum = (float)_minimum;
        _singleMaximum = (float)_maximum;
        _decimalMinimum = ToDecimalBound(_minimum);
        _decimalMaximum = ToDecimalBound(_maximum);
        // An integer is at least the minimum exactly when it is at least the minimum rounded up, and likewise down for the maximum.
        _integerMinimum = (Int128)Math.Clamp(Math.Ceiling(_minimum), -IntegerBoundLimit, IntegerBoundLimit);
        _integerMaximum = (Int128)Math.Clamp(Math.Floor(_maximum), -IntegerBoundLimit, IntegerBoundLimit);
    }

    /// <summary>
    /// Gets whether a minimum or a maximum is set; otherwise every value, including NaN, is in range.
    /// </summary>
    public bool IsBounded { get; }

    public static bool HasBounds(ModbusRegisterAttribute attribute)
        => !double.IsNaN(attribute.Minimum) || !double.IsNaN(attribute.Maximum);

    // NaN fails both comparisons, so it is outside every set range.
    public bool Contains(double value) => !IsBounded || (value >= _minimum && value <= _maximum);

    public bool Contains(float value) => !IsBounded || (value >= _singleMinimum && value <= _singleMaximum);

    public bool Contains(decimal value) => !IsBounded || (value >= _decimalMinimum && value <= _decimalMaximum);

    public bool Contains(Int128 value) => !IsBounded || (value >= _integerMinimum && value <= _integerMaximum);

    public object? GetValueOrNull(double value) => Contains(value) ? value : null;

    public object? GetValueOrNull(float value) => Contains(value) ? value : null;

    public object? GetValueOrNull(decimal value) => Contains(value) ? value : null;

    private static decimal ToDecimalBound(double value)
    {
        if (value <= (double)decimal.MinValue)
        {
            return decimal.MinValue;
        }

        return value >= (double)decimal.MaxValue ? decimal.MaxValue : (decimal)value;
    }
}
