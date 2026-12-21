using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Immutable;

namespace Namotion.ZWave.CommandClasses;

/// <summary>
/// Writing and validation helpers of the generated encoders.
/// </summary>
internal static class ZWaveEncoding
{
    public static void ThrowIfVersionUnsupported(byte version, byte minimumVersion, string command)
    {
        if (version < minimumVersion)
        {
            throw new ArgumentOutOfRangeException(nameof(version), version, $"{command} exists from command class version {minimumVersion}.");
        }
    }

    /// <summary>
    /// Shifts a field value into its bits, failing when it does not fit the mask. The mask is one contiguous run of bits.
    /// </summary>
    public static byte Field(int value, int mask, int shift, string name)
    {
        if (value < 0 || value > mask >> shift)
        {
            throw new ArgumentOutOfRangeException(name, value, $"The value of {name} does not fit its field (mask 0x{mask:X2}).");
        }

        return (byte)(value << shift);
    }

    public static byte Flag(bool value, int mask) => value ? (byte)mask : (byte)0;

    /// <summary>
    /// Gets the common length of the parameters that share one size field; -1 marks an absent parameter, and 0 is returned when all are absent.
    /// </summary>
    public static int SharedLength(string command, string sizeField, params ReadOnlySpan<int> lengths)
    {
        var shared = -1;
        foreach (var length in lengths)
        {
            if (length < 0)
            {
                continue;
            }

            if (shared >= 0 && shared != length)
            {
                throw new InvalidOperationException($"The parameters of {command} that share the size field {sizeField} have different lengths ({shared} and {length}).");
            }

            shared = length;
        }

        return Math.Max(shared, 0);
    }

    public static ImmutableArray<T> OrEmpty<T>(ImmutableArray<T> entries) => entries.IsDefault ? [] : entries;

    public static ImmutableArray<T> OrEmpty<T>(ImmutableArray<T>? entries) => entries is { IsDefault: false } value ? value : [];

    public static int Count<T>(ImmutableArray<T> entries) => OrEmpty(entries).Length;

    /// <summary>Gets the number of entries, or -1 when the group is absent.</summary>
    public static int Count<T>(ImmutableArray<T>? entries) => entries is null ? -1 : OrEmpty(entries).Length;

    public static InvalidOperationException MissingParameter(string command, string parameter)
        => new($"{command}.{parameter} must be set, as a later parameter is set.");

    public static InvalidOperationException UnexpectedParameter(string command, string parameter)
        => new($"{command}.{parameter} must not be set, as its condition excludes it.");

    public static void WriteByte(IBufferWriter<byte> buffer, byte value)
    {
        buffer.GetSpan(1)[0] = value;
        buffer.Advance(1);
    }

    public static void WriteUInt16(IBufferWriter<byte> buffer, ushort value)
    {
        BinaryPrimitives.WriteUInt16BigEndian(buffer.GetSpan(2), value);
        buffer.Advance(2);
    }

    public static void WriteUInt24(IBufferWriter<byte> buffer, uint value, string name)
    {
        if (value > 0xFFFFFFu)
        {
            throw new ArgumentOutOfRangeException(name, value, $"The value of {name} does not fit in three bytes.");
        }

        var span = buffer.GetSpan(3);
        span[0] = (byte)(value >> 16);
        span[1] = (byte)(value >> 8);
        span[2] = (byte)value;
        buffer.Advance(3);
    }

    public static void WriteUInt32(IBufferWriter<byte> buffer, uint value)
    {
        BinaryPrimitives.WriteUInt32BigEndian(buffer.GetSpan(4), value);
        buffer.Advance(4);
    }

    public static void WriteBytes(IBufferWriter<byte> buffer, ReadOnlySpan<byte> value) => buffer.Write(value);

    public static void WriteFixed(IBufferWriter<byte> buffer, ReadOnlySpan<byte> value, int length, string name)
    {
        if (value.Length != length)
        {
            throw new ArgumentOutOfRangeException(name, value.Length, $"{name} must have {length} bytes.");
        }

        buffer.Write(value);
    }
}
