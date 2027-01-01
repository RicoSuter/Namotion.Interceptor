namespace Namotion.Devices.RtspCameras.Tests.Testing;

/// <summary>Writes the bits of an H.264 unit, to build parameter sets for tests.</summary>
public sealed class H264BitWriter
{
    private readonly List<bool> _bits = [];

    public H264BitWriter WriteBits(int count, uint value)
    {
        for (var index = count - 1; index >= 0; index--)
        {
            _bits.Add((value >> index & 1) != 0);
        }

        return this;
    }

    public H264BitWriter WriteFlag(bool value) => WriteBits(1, value ? 1u : 0u);

    public H264BitWriter WriteUnsigned(uint value)
    {
        var length = 32 - int.LeadingZeroCount((int)(value + 1));
        return WriteBits(length - 1, 0).WriteBits(length, value + 1);
    }

    public H264BitWriter WriteSigned(int value) => WriteUnsigned(value > 0 ? (uint)(2 * value - 1) : (uint)(-2 * value));

    /// <summary>The unit with the given header byte, the stop bit and the emulation prevention bytes.</summary>
    public byte[] ToUnit(byte header)
    {
        List<bool> bits = [.. _bits, true];
        var unit = new List<byte> { header };
        var zeros = 0;
        for (var start = 0; start < bits.Count; start += 8)
        {
            var value = 0;
            for (var index = 0; index < 8; index++)
            {
                value = value << 1 | (start + index < bits.Count && bits[start + index] ? 1 : 0);
            }

            if (zeros >= 2 && value <= 3)
            {
                unit.Add(3);
                zeros = 0;
            }

            unit.Add((byte)value);
            zeros = value == 0 ? zeros + 1 : 0;
        }

        return unit.ToArray();
    }
}
