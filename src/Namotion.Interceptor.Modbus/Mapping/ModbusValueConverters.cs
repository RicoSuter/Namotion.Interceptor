using System.Globalization;
using Namotion.Interceptor.Modbus.Attributes;

namespace Namotion.Interceptor.Modbus.Mapping;

/// <summary>
/// Converts the raw wire bytes of one mapping into the boxed property value, or <c>null</c> when the value is not available.
/// </summary>
internal delegate object? ModbusValueReader(ReadOnlySpan<byte> raw, int scaleFactorExponent);

internal static class ModbusValueConverters
{
    private const int MaximumDecimalExponent = 28;

    // 2^96: the smallest float magnitude that no longer fits in a decimal.
    private const float DecimalFloatLimit = 79228162514264337593543950336f;

    private static readonly object True = true;
    private static readonly object False = false;

    private static readonly decimal[] PowersOfTen = CreatePowersOfTen();
    private static readonly decimal[] NegativePowersOfTen = CreateNegativePowersOfTen();

    private static readonly decimal MinimumTimeSpanSeconds = (decimal)TimeSpan.MinValue.Ticks / TimeSpan.TicksPerSecond;
    private static readonly decimal MaximumTimeSpanSeconds = (decimal)TimeSpan.MaxValue.Ticks / TimeSpan.TicksPerSecond;

    public static ModbusValueReader Create(ModbusRegisterAttribute attribute, Type propertyType, string propertyPath, bool hasDynamicScale)
    {
        var targetType = Nullable.GetUnderlyingType(propertyType) ?? propertyType;
        var isNullable = IsNullable(propertyType);

        var dataType = attribute.DataType;
        var isScaled = hasDynamicScale || attribute.Scale is not 1.0;

        ValidateNotAvailableValue(attribute, isNullable, propertyPath);
        ValidateRange(attribute, targetType, isNullable, propertyPath);

        switch (dataType)
        {
            case ModbusDataType.String:
                RequireTarget(propertyPath, targetType == typeof(string), dataType, targetType);
                RequireUnscaled(propertyPath, isScaled, targetType);
                return static (raw, _) => ModbusRegisterCodec.ReadString(raw);

            case ModbusDataType.Boolean:
                RequireTarget(propertyPath, targetType == typeof(bool), dataType, targetType);
                RequireUnscaled(propertyPath, isScaled, targetType);
                return static (raw, _) => raw[0] != 0 ? True : False;

            case ModbusDataType.F32:
                return CreateFloatReader(attribute, targetType, propertyPath, isNullable, hasDynamicScale, isScaled);

            default:
                return IsScalableTarget(targetType)
                    ? CreateScaledIntegerReader(attribute, targetType, propertyPath, hasDynamicScale)
                    : CreateUnscaledIntegerReader(attribute, targetType, propertyPath, isScaled);
        }
    }

    /// <summary>Gets whether a property of <paramref name="propertyType"/> can hold <c>null</c>.</summary>
    public static bool IsNullable(Type propertyType)
        => !propertyType.IsValueType || Nullable.GetUnderlyingType(propertyType) is not null;

    private static void ValidateNotAvailableValue(ModbusRegisterAttribute attribute, bool isNullable, string propertyPath)
    {
        if (attribute.NotAvailableValue == ModbusNotAvailableValue.None)
        {
            return;
        }

        if (!isNullable)
        {
            throw ModbusConfigurationException.ForMapping(propertyPath, "NotAvailableValue requires a nullable property type.");
        }

        if (attribute.DataType is ModbusDataType.Boolean or ModbusDataType.F32 or ModbusDataType.String)
        {
            throw ModbusConfigurationException.ForMapping(propertyPath, $"NotAvailableValue is not supported for {attribute.DataType}.");
        }
    }

    private static void ValidateRange(ModbusRegisterAttribute attribute, Type targetType, bool isNullable, string propertyPath)
    {
        if (!ModbusValueRange.HasBounds(attribute))
        {
            return;
        }

        if (!isNullable)
        {
            throw ModbusConfigurationException.ForMapping(propertyPath, "Minimum and Maximum require a nullable property type.");
        }

        if (attribute.DataType is ModbusDataType.Boolean or ModbusDataType.String)
        {
            throw ModbusConfigurationException.ForMapping(propertyPath, $"Minimum and Maximum are not supported for {attribute.DataType}.");
        }

        if (targetType == typeof(bool) || targetType == typeof(TimeSpan) || targetType.IsEnum)
        {
            throw ModbusConfigurationException.ForMapping(propertyPath, $"Minimum and Maximum are not supported for {targetType.Name} properties.");
        }
    }

    private static bool IsScalableTarget(Type targetType)
        => targetType == typeof(decimal) || targetType == typeof(double) || targetType == typeof(float) || targetType == typeof(TimeSpan);

    private static ModbusValueReader CreateFloatReader(
        ModbusRegisterAttribute attribute, Type targetType, string propertyPath,
        bool isNullable, bool hasDynamicScale, bool isScaled)
    {
        var wordOrder = attribute.WordOrder;
        var staticScale = attribute.Scale;
        var range = new ModbusValueRange(attribute);
        if (targetType == typeof(float))
        {
            return (raw, exponent) =>
            {
                var value = ModbusRegisterCodec.ReadSingle(raw, wordOrder);
                return range.GetValueOrNull(isScaled ? (float)ApplyDoubleScale(value, hasDynamicScale, staticScale, exponent) : value);
            };
        }

        if (targetType == typeof(double))
        {
            return (raw, exponent) => range.GetValueOrNull(
                ApplyDoubleScale(ModbusRegisterCodec.ReadSingle(raw, wordOrder), hasDynamicScale, staticScale, exponent));
        }

        if (targetType == typeof(decimal))
        {
            var decimalScale = ToDecimalScale(propertyPath, staticScale);
            return (raw, exponent) =>
            {
                var value = ModbusRegisterCodec.ReadSingle(raw, wordOrder);
                // Also true for NaN, which fails every comparison.
                if (isNullable && !(Math.Abs(value) < DecimalFloatLimit))
                {
                    return null;
                }

                return range.GetValueOrNull(ToDecimal(value) * GetDecimalScale(hasDynamicScale, decimalScale, exponent));
            };
        }

        if (targetType == typeof(TimeSpan))
        {
            return CreateFloatTimeSpanReader(attribute, propertyPath, isNullable, hasDynamicScale);
        }

        throw ModbusConfigurationException.ForMapping(propertyPath, $"F32 requires a float, double, decimal or TimeSpan property, not {targetType.Name}.");
    }

    private static ModbusValueReader CreateFloatTimeSpanReader(
        ModbusRegisterAttribute attribute, string propertyPath, bool isNullable, bool hasDynamicScale)
    {
        var wordOrder = attribute.WordOrder;
        var decimalScale = ToDecimalScale(propertyPath, attribute.Scale);
        return (raw, exponent) =>
        {
            var value = ModbusRegisterCodec.ReadSingle(raw, wordOrder);
            if (!isNullable)
            {
                return ToTimeSpan(ToDecimal(value) * GetDecimalScale(hasDynamicScale, decimalScale, exponent));
            }

            // Also true for NaN, which fails every comparison.
            if (!(Math.Abs(value) < DecimalFloatLimit))
            {
                return null;
            }

            return TryToTimeSpan(ToDecimal(value) * GetDecimalScale(hasDynamicScale, decimalScale, exponent), out var timeSpan) ? timeSpan : null;
        };
    }

    private static ModbusValueReader CreateScaledIntegerReader(
        ModbusRegisterAttribute attribute, Type targetType, string propertyPath, bool hasDynamicScale)
    {
        var dataType = attribute.DataType;
        var wordOrder = attribute.WordOrder;
        var notAvailableValue = attribute.NotAvailableValue;
        var staticScale = attribute.Scale;
        var range = new ModbusValueRange(attribute);

        if (targetType == typeof(decimal))
        {
            var decimalScale = ToDecimalScale(propertyPath, staticScale);
            return (raw, exponent) => ModbusRegisterCodec.IsNotAvailable(raw, dataType, wordOrder, notAvailableValue)
                ? null
                : range.GetValueOrNull((decimal)ModbusRegisterCodec.ReadInteger(raw, dataType, wordOrder) * GetDecimalScale(hasDynamicScale, decimalScale, exponent));
        }

        if (targetType == typeof(TimeSpan))
        {
            var decimalScale = ToDecimalScale(propertyPath, staticScale);
            return (raw, exponent) => ModbusRegisterCodec.IsNotAvailable(raw, dataType, wordOrder, notAvailableValue)
                ? null
                : ToTimeSpan((decimal)ModbusRegisterCodec.ReadInteger(raw, dataType, wordOrder) * GetDecimalScale(hasDynamicScale, decimalScale, exponent));
        }

        if (targetType == typeof(double))
        {
            return (raw, exponent) => ModbusRegisterCodec.IsNotAvailable(raw, dataType, wordOrder, notAvailableValue)
                ? null
                : range.GetValueOrNull(ApplyDoubleScale((double)ModbusRegisterCodec.ReadInteger(raw, dataType, wordOrder), hasDynamicScale, staticScale, exponent));
        }

        return (raw, exponent) => ModbusRegisterCodec.IsNotAvailable(raw, dataType, wordOrder, notAvailableValue)
            ? null
            : range.GetValueOrNull((float)ApplyDoubleScale((double)ModbusRegisterCodec.ReadInteger(raw, dataType, wordOrder), hasDynamicScale, staticScale, exponent));
    }

    private static ModbusValueReader CreateUnscaledIntegerReader(
        ModbusRegisterAttribute attribute, Type targetType, string propertyPath, bool isScaled)
    {
        var dataType = attribute.DataType;
        var wordOrder = attribute.WordOrder;
        var notAvailableValue = attribute.NotAvailableValue;

        RequireUnscaled(propertyPath, isScaled, targetType);

        if (targetType == typeof(bool))
        {
            return (raw, _) =>
            {
                if (ModbusRegisterCodec.IsNotAvailable(raw, dataType, wordOrder, notAvailableValue))
                {
                    return null;
                }

                return ModbusRegisterCodec.ReadInteger(raw, dataType, wordOrder) != Int128.Zero ? True : False;
            };
        }

        if (targetType.IsEnum)
        {
            RequireIntegralRange(propertyPath, dataType, Enum.GetUnderlyingType(targetType));
            return (raw, _) => ModbusRegisterCodec.IsNotAvailable(raw, dataType, wordOrder, notAvailableValue)
                ? null
                : ToEnum(targetType, ModbusRegisterCodec.ReadInteger(raw, dataType, wordOrder));
        }

        var typeCode = Type.GetTypeCode(targetType);
        var range = new ModbusValueRange(attribute);
        RequireIntegralRange(propertyPath, dataType, targetType);
        return (raw, _) =>
        {
            if (ModbusRegisterCodec.IsNotAvailable(raw, dataType, wordOrder, notAvailableValue))
            {
                return null;
            }

            var value = ModbusRegisterCodec.ReadInteger(raw, dataType, wordOrder);
            return range.Contains(value) ? BoxIntegral(value, typeCode) : null;
        };
    }

    private static object BoxIntegral(Int128 value, TypeCode typeCode) => typeCode switch
    {
        TypeCode.Byte => (byte)value,
        TypeCode.SByte => (sbyte)value,
        TypeCode.Int16 => (short)value,
        TypeCode.UInt16 => (ushort)value,
        TypeCode.Int32 => (int)value,
        TypeCode.UInt32 => (uint)value,
        TypeCode.Int64 => (long)value,
        TypeCode.UInt64 => (ulong)value,
        _ => throw new ArgumentOutOfRangeException(nameof(typeCode), typeCode, null)
    };

    // Enum.ToObject has no Int128 overload; a negative value only occurs for a signed underlying type.
    private static object ToEnum(Type enumType, Int128 value)
        => value < Int128.Zero ? Enum.ToObject(enumType, (long)value) : Enum.ToObject(enumType, (ulong)value);

    private static void RequireIntegralRange(string propertyPath, ModbusDataType dataType, Type targetType)
    {
        if (GetDataTypeRange(dataType) is not { } dataRange ||
            GetIntegralTypeRange(targetType) is not { } targetRange)
        {
            throw ModbusConfigurationException.ForMapping(propertyPath, $"{dataType} cannot be converted to {targetType.Name}.");
        }

        if (dataRange.Minimum < targetRange.Minimum || dataRange.Maximum > targetRange.Maximum)
        {
            throw ModbusConfigurationException.ForMapping(propertyPath, $"{targetType.Name} cannot hold every {dataType} value.");
        }
    }

    /// <summary>
    /// Gets the range of an integer data type, or <c>null</c> for any other data type.
    /// </summary>
    public static (decimal Minimum, decimal Maximum)? GetDataTypeRange(ModbusDataType dataType) => dataType switch
    {
        ModbusDataType.U16 => (0m, ushort.MaxValue),
        ModbusDataType.S16 => (short.MinValue, short.MaxValue),
        ModbusDataType.U32 => (0m, uint.MaxValue),
        ModbusDataType.S32 => (int.MinValue, int.MaxValue),
        ModbusDataType.U64 => (0m, ulong.MaxValue),
        ModbusDataType.S64 => (long.MinValue, long.MaxValue),
        _ => null
    };

    private static (decimal Minimum, decimal Maximum)? GetIntegralTypeRange(Type type) => Type.GetTypeCode(type) switch
    {
        TypeCode.Byte => (byte.MinValue, byte.MaxValue),
        TypeCode.SByte => (sbyte.MinValue, sbyte.MaxValue),
        TypeCode.Int16 => (short.MinValue, short.MaxValue),
        TypeCode.UInt16 => (ushort.MinValue, ushort.MaxValue),
        TypeCode.Int32 => (int.MinValue, int.MaxValue),
        TypeCode.UInt32 => (uint.MinValue, uint.MaxValue),
        TypeCode.Int64 => (long.MinValue, long.MaxValue),
        TypeCode.UInt64 => (ulong.MinValue, ulong.MaxValue),
        _ => null
    };

    // Divides for negative exponents: 10^-n is not exact in binary, so 3 * 0.1 would give 0.30000000000000004.
    private static double ApplyDoubleScale(double value, bool hasDynamicScale, double staticScale, int exponent)
    {
        if (!hasDynamicScale)
        {
            return value * staticScale;
        }

        var scaled = exponent < 0 ? value / Math.Pow(10, -exponent) : value * Math.Pow(10, exponent);
        return staticScale is 1.0 ? scaled : scaled * staticScale;
    }

    private static decimal GetDecimalScale(bool hasDynamicScale, decimal staticScale, int exponent)
    {
        if (!hasDynamicScale)
        {
            return staticScale;
        }

        if (exponent is < -MaximumDecimalExponent or > MaximumDecimalExponent)
        {
            throw new OverflowException($"Scale factor exponent {exponent} is outside the decimal range.");
        }

        var power = exponent < 0 ? NegativePowersOfTen[-exponent] : PowersOfTen[exponent];
        return staticScale == 1m ? power : staticScale * power;
    }

    // A float holds about 7 digits: a direct cast rounds 16777216f to 16777220, a cast via double turns 230.1f into
    // 230.100006103516. The shortest round-trip string keeps the value the device sent without binary noise.
    private static decimal ToDecimal(float value)
    {
        if (!float.IsFinite(value))
        {
            throw new OverflowException($"F32 value {value} cannot be converted to decimal.");
        }

        Span<char> buffer = stackalloc char[32];
        value.TryFormat(buffer, out var written, default, CultureInfo.InvariantCulture);
        return decimal.Parse(buffer[..written], NumberStyles.Float, CultureInfo.InvariantCulture);
    }

    private static object ToTimeSpan(decimal seconds)
        => TryToTimeSpan(seconds, out var value) ? value : throw new OverflowException($"{seconds} seconds is outside the TimeSpan range.");

    // Truncates to whole ticks.
    private static bool TryToTimeSpan(decimal seconds, out TimeSpan value)
    {
        if (seconds < MinimumTimeSpanSeconds || seconds > MaximumTimeSpanSeconds)
        {
            value = default;
            return false;
        }

        value = TimeSpan.FromTicks((long)(seconds * TimeSpan.TicksPerSecond));
        return true;
    }

    private static decimal ToDecimalScale(string propertyPath, double scale)
    {
        try
        {
            return (decimal)scale;
        }
        catch (OverflowException)
        {
            throw ModbusConfigurationException.ForMapping(propertyPath, "Scale is outside the decimal range.");
        }
    }

    private static decimal[] CreatePowersOfTen()
    {
        var powers = new decimal[MaximumDecimalExponent + 1];
        powers[0] = 1m;
        for (var exponent = 1; exponent <= MaximumDecimalExponent; exponent++)
        {
            powers[exponent] = powers[exponent - 1] * 10m;
        }

        return powers;
    }

    private static decimal[] CreateNegativePowersOfTen()
    {
        var powers = new decimal[MaximumDecimalExponent + 1];
        for (var exponent = 0; exponent <= MaximumDecimalExponent; exponent++)
        {
            powers[exponent] = new decimal(1, 0, 0, false, (byte)exponent);
        }

        return powers;
    }

    private static void RequireTarget(string propertyPath, bool condition, ModbusDataType dataType, Type targetType)
    {
        if (!condition)
        {
            throw ModbusConfigurationException.ForMapping(propertyPath, $"{dataType} cannot be converted to {targetType.Name}.");
        }
    }

    private static void RequireUnscaled(string propertyPath, bool isScaled, Type targetType)
    {
        if (isScaled)
        {
            throw ModbusConfigurationException.ForMapping(propertyPath, $"Scaling requires a float, double, decimal or TimeSpan property, not {targetType.Name}.");
        }
    }
}
