using System.Collections.Immutable;

namespace Namotion.ZWave.CommandClasses;

/// <summary>
/// Value equality of the byte and array members of commands: bytes compare by content, and an array compares element
/// by element, with a default array equal to an empty one.
/// </summary>
internal static class ZWaveEquality
{
    public static bool BytesEqual(ReadOnlyMemory<byte> value, ReadOnlyMemory<byte> other) => value.Span.SequenceEqual(other.Span);

    public static bool BytesEqual(ReadOnlyMemory<byte>? value, ReadOnlyMemory<byte>? other)
        => value.HasValue == other.HasValue && BytesEqual(value.GetValueOrDefault(), other.GetValueOrDefault());

    public static bool ArraysEqual<T>(ImmutableArray<T> value, ImmutableArray<T> other)
    {
        var left = ZWaveEncoding.OrEmpty(value);
        var right = ZWaveEncoding.OrEmpty(other);
        if (left.Length != right.Length)
        {
            return false;
        }

        for (var index = 0; index < left.Length; index++)
        {
            if (!EqualityComparer<T>.Default.Equals(left[index], right[index]))
            {
                return false;
            }
        }

        return true;
    }

    public static bool ArraysEqual<T>(ImmutableArray<T>? value, ImmutableArray<T>? other)
        => value.HasValue == other.HasValue && ArraysEqual(value.GetValueOrDefault(), other.GetValueOrDefault());

    public static void AddBytes(ref HashCode hash, ReadOnlyMemory<byte> value)
    {
        hash.Add(value.Length);
        hash.AddBytes(value.Span);
    }

    public static void AddBytes(ref HashCode hash, ReadOnlyMemory<byte>? value)
    {
        if (value is { } bytes)
        {
            AddBytes(ref hash, bytes);
        }
        else
        {
            hash.Add(-1);
        }
    }

    public static void AddArray<T>(ref HashCode hash, ImmutableArray<T> value)
    {
        var entries = ZWaveEncoding.OrEmpty(value);
        hash.Add(entries.Length);
        foreach (var entry in entries)
        {
            hash.Add(entry);
        }
    }

    public static void AddArray<T>(ref HashCode hash, ImmutableArray<T>? value)
    {
        if (value is { } entries)
        {
            AddArray(ref hash, entries);
        }
        else
        {
            hash.Add(-1);
        }
    }
}
