namespace Namotion.ZWave.CommandClasses;

public sealed partial record ConfigurationReport
{
    /// <summary>Gets the value as a signed integer, or null when its size is not 1, 2 or 4 bytes.</summary>
    public int? Value => ConfigurationValue.Length is 1 or 2 or 4 ? (int?)ZWaveNumber.Decode(ConfigurationValue.Span, 0) : null;
}

public sealed partial record ConfigurationSet
{
    /// <summary>
    /// Creates a set of a signed value of <paramref name="size"/> bytes.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The size is not 1, 2 or 4, or the value does not fit it.</exception>
    public static ConfigurationSet Create(byte parameterNumber, int value, byte size)
    {
        if (!FitsSize(value, size))
        {
            throw new ArgumentOutOfRangeException(nameof(value), value, $"The value does not fit a signed integer of {size} bytes, or the size is not 1, 2 or 4.");
        }

        var bytes = new byte[size];
        for (var index = 0; index < size; index++)
        {
            bytes[index] = (byte)(value >> (8 * (size - 1 - index)));
        }

        return new ConfigurationSet { ParameterNumber = parameterNumber, Default = false, ConfigurationValue = bytes };
    }

    /// <summary>Creates a set that restores the default value of a parameter.</summary>
    public static ConfigurationSet CreateDefault(byte parameterNumber)
        => new() { ParameterNumber = parameterNumber, Default = true, ConfigurationValue = new byte[] { 0x00 } };

    private static bool FitsSize(int value, byte size) => size switch
    {
        1 => value is >= sbyte.MinValue and <= sbyte.MaxValue,
        2 => value is >= short.MinValue and <= short.MaxValue,
        4 => true,
        _ => false
    };
}
