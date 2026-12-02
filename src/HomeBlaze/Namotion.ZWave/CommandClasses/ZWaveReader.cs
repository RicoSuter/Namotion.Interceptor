using System.Buffers.Binary;

namespace Namotion.ZWave.CommandClasses;

/// <summary>
/// Reads big-endian values from a payload. A failed read consumes nothing.
/// </summary>
internal ref struct ZWaveReader
{
    private ReadOnlySpan<byte> _remaining;

    public ZWaveReader(ReadOnlySpan<byte> payload)
    {
        _remaining = payload;
    }

    public readonly int Remaining => _remaining.Length;

    public readonly bool IsEnd => _remaining.IsEmpty;

    public bool TryReadByte(out byte value)
    {
        if (_remaining.IsEmpty)
        {
            value = 0;
            return false;
        }

        value = _remaining[0];
        _remaining = _remaining[1..];
        return true;
    }

    public bool TryReadUInt16(out ushort value)
    {
        if (_remaining.Length < 2)
        {
            value = 0;
            return false;
        }

        value = BinaryPrimitives.ReadUInt16BigEndian(_remaining);
        _remaining = _remaining[2..];
        return true;
    }

    public bool TryReadUInt24(out uint value)
    {
        if (_remaining.Length < 3)
        {
            value = 0;
            return false;
        }

        value = (uint)(_remaining[0] << 16 | _remaining[1] << 8 | _remaining[2]);
        _remaining = _remaining[3..];
        return true;
    }

    public bool TryReadUInt32(out uint value)
    {
        if (_remaining.Length < 4)
        {
            value = 0;
            return false;
        }

        value = BinaryPrimitives.ReadUInt32BigEndian(_remaining);
        _remaining = _remaining[4..];
        return true;
    }

    public bool TryReadBytes(int length, out ReadOnlySpan<byte> value)
    {
        if (length < 0 || length > _remaining.Length)
        {
            value = default;
            return false;
        }

        value = _remaining[..length];
        _remaining = _remaining[length..];
        return true;
    }
}
