namespace Namotion.ZWave.CommandClasses;

/// <summary>
/// The level values of Basic, Binary Switch and Multilevel Switch.
/// </summary>
public static class ZWaveLevel
{
    /// <summary>
    /// Reads a level: 0 to 99 as is, 0xFF (on at the last level) as 99, any other value (0xFE: unknown) as null.
    /// </summary>
    public static byte? ToLevel(byte value) => value switch
    {
        <= 99 => value,
        0xFF => (byte)99,
        _ => null
    };

    /// <summary>
    /// Reads an on/off state: 0 is off, 1 to 99 and 0xFF are on, any other value (0xFE: unknown) is null.
    /// </summary>
    public static bool? ToOnOff(byte value) => value switch
    {
        0 => false,
        <= 99 or 0xFF => true,
        _ => null
    };
}
