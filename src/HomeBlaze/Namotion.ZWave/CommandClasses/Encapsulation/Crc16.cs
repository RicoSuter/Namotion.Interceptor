namespace Namotion.ZWave.CommandClasses;

/// <summary>
/// CRC-16-CCITT (polynomial 0x1021, start value 0x1D0F) of the CRC-16 encapsulation.
/// </summary>
internal static class Crc16
{
    private const ushort Polynomial = 0x1021;
    private const ushort InitialValue = 0x1D0F;

    public static ushort Compute(ReadOnlySpan<byte> data) => Update(InitialValue, data);

    /// <summary>Computes the checksum of a command from its command class ID, command ID and payload.</summary>
    public static ushort Compute(byte commandClass, byte command, ReadOnlySpan<byte> payload)
        => Update(Update(Update(InitialValue, commandClass), command), payload);

    private static ushort Update(ushort crc, ReadOnlySpan<byte> data)
    {
        foreach (var value in data)
        {
            crc = Update(crc, value);
        }

        return crc;
    }

    private static ushort Update(ushort crc, byte value)
    {
        crc ^= (ushort)(value << 8);
        for (var bit = 0; bit < 8; bit++)
        {
            crc = (crc & 0x8000) != 0 ? (ushort)((crc << 1) ^ Polynomial) : (ushort)(crc << 1);
        }

        return crc;
    }
}
