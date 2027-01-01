namespace Namotion.Devices.RtspCameras.H264;

/// <summary>
/// Reads the bit fields of an H.264 unit, after its header byte and without the emulation prevention bytes.
/// Throws <see cref="CameraException"/> when the unit ends early.
/// </summary>
internal sealed class BitReader
{
    private readonly byte[] _data;
    private int _position;

    public BitReader(ReadOnlySpan<byte> unit)
    {
        var data = new byte[unit.Length];
        var length = 0;
        var zeros = 0;
        for (var index = 1; index < unit.Length; index++)
        {
            var value = unit[index];
            if (zeros >= 2 && value == 3)
            {
                zeros = 0;
                continue;
            }

            zeros = value == 0 ? zeros + 1 : 0;
            data[length++] = value;
        }

        _data = data[..length];
    }

    public int ReadBits(int count)
    {
        var value = 0;
        for (var index = 0; index < count; index++, _position++)
        {
            if (_position >= _data.Length * 8)
            {
                throw new CameraException("The video description of the camera is incomplete.");
            }

            value = value << 1 | (_data[_position >> 3] >> (7 - (_position & 7)) & 1);
        }

        return value;
    }

    public bool ReadFlag() => ReadBits(1) != 0;

    /// <summary>
    /// An unsigned Exp-Golomb value of at most 16 leading zeros. That covers every size field. The standard allows larger
    /// picture order count offsets, which are rejected.
    /// </summary>
    public int ReadUnsigned()
    {
        var zeros = 0;
        while (!ReadFlag())
        {
            if (++zeros > 16)
            {
                throw new CameraException("The video description of the camera is damaged.");
            }
        }

        return (1 << zeros) - 1 + ReadBits(zeros);
    }

    public int ReadSigned()
    {
        var value = ReadUnsigned();
        return (value & 1) != 0 ? (value + 1) / 2 : -(value / 2);
    }
}
