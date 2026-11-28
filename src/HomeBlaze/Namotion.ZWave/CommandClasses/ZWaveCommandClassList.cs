using System.Collections.Immutable;

namespace Namotion.ZWave.CommandClasses;

/// <summary>
/// The command classes a node or endpoint supports and controls, as a node information frame or a Multi Channel
/// Capability Report lists them.
/// </summary>
public sealed record ZWaveCommandClassList(ImmutableArray<ZWaveCommandClassId> Supported, ImmutableArray<ZWaveCommandClassId> Controlled)
{
    private const byte SupportControlMark = 0xEF;
    private const byte FirstExtendedCommandClass = 0xF1;

    /// <summary>
    /// Gets whether the other list has the same supported and controlled command classes in the same order.
    /// </summary>
    public bool Equals(ZWaveCommandClassList? other)
        => other is not null && ZWaveEquality.ArraysEqual(Supported, other.Supported) && ZWaveEquality.ArraysEqual(Controlled, other.Controlled);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = new HashCode();
        ZWaveEquality.AddArray(ref hash, Supported);
        ZWaveEquality.AddArray(ref hash, Controlled);
        return hash.ToHashCode();
    }

    /// <summary>
    /// Parses a list: the command classes after the mark 0xEF are controlled. Extended command classes (a first byte of
    /// 0xF1 to 0xFF and a second byte) are skipped.
    /// </summary>
    public static ZWaveCommandClassList Parse(ReadOnlySpan<byte> list)
    {
        var supported = ImmutableArray.CreateBuilder<ZWaveCommandClassId>();
        var controlled = ImmutableArray.CreateBuilder<ZWaveCommandClassId>();
        var isControlled = false;
        var index = 0;
        while (index < list.Length)
        {
            var value = list[index];
            if (value == SupportControlMark)
            {
                isControlled = true;
            }
            else if (value < FirstExtendedCommandClass)
            {
                (isControlled ? controlled : supported).Add((ZWaveCommandClassId)value);
            }

            index += value >= FirstExtendedCommandClass ? 2 : 1;
        }

        return new ZWaveCommandClassList(supported.ToImmutable(), controlled.ToImmutable());
    }
}
