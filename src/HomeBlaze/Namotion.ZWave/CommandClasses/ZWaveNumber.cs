namespace Namotion.ZWave.CommandClasses;

/// <summary>
/// Numbers with a precision, as Multilevel Sensor, Meter and Thermostat Setpoint use them: a signed big-endian integer of
/// 1 to 4 bytes divided by 10^precision.
/// </summary>
public static class ZWaveNumber
{
    private const int MaximumPrecision = 7;

    private static readonly decimal[] PowersOfTen = [1m, 10m, 100m, 1_000m, 10_000m, 100_000m, 1_000_000m, 10_000_000m];

    /// <summary>
    /// Decodes a number, or returns null when the value has not 1 to 4 bytes or the precision is not 0 to 7.
    /// </summary>
    public static decimal? Decode(ReadOnlySpan<byte> value, int precision)
    {
        if (value.Length is < 1 or > 4 || precision is < 0 or > MaximumPrecision)
        {
            return null;
        }

        long integer = (sbyte)value[0];
        for (var index = 1; index < value.Length; index++)
        {
            integer = (integer << 8) | value[index];
        }

        return integer / PowersOfTen[precision];
    }

    /// <summary>
    /// Encodes a number with the smallest precision (at most 7, rounding beyond, midpoints away from zero) that
    /// represents it and the smallest size of 1, 2 or 4 bytes. A value too large for 4 bytes at that precision gets a
    /// smaller precision.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value does not fit 4 bytes, even rounded to an integer.</exception>
    public static byte[] Encode(decimal value, out byte precision)
    {
        // Checked before any scaling, which keeps value * 10^7 far inside the decimal range.
        var integer = decimal.Round(value, MidpointRounding.AwayFromZero);
        if (integer < int.MinValue || integer > int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(value), value, "The value does not fit a 4-byte Z-Wave number.");
        }

        var rounded = decimal.Round(value, MaximumPrecision, MidpointRounding.AwayFromZero);
        var digits = 0;
        while (decimal.Truncate(rounded * PowersOfTen[digits]) != rounded * PowersOfTen[digits])
        {
            digits++;
        }

        for (; digits > 0; digits--)
        {
            // Scales the original value, as rounding the already rounded one again can carry a midpoint up.
            var scaled = decimal.Round(value * PowersOfTen[digits], MidpointRounding.AwayFromZero);
            if (scaled >= int.MinValue && scaled <= int.MaxValue)
            {
                precision = (byte)digits;
                return ToBytes((int)scaled);
            }
        }

        precision = 0;
        return ToBytes((int)integer);
    }

    private static byte[] ToBytes(int value)
    {
        if (value is >= sbyte.MinValue and <= sbyte.MaxValue)
        {
            return [(byte)value];
        }

        if (value is >= short.MinValue and <= short.MaxValue)
        {
            return [(byte)(value >> 8), (byte)value];
        }

        return [(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value];
    }
}
