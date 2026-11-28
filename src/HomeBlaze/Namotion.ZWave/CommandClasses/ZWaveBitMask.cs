using System.Collections.Immutable;

namespace Namotion.ZWave.CommandClasses;

/// <summary>
/// The bit masks of supported reports.
/// </summary>
public static class ZWaveBitMask
{
    /// <summary>
    /// Gets the values of the set bits, where bit n of byte i stands for <paramref name="startValue"/> + 8 i + n.
    /// </summary>
    public static ImmutableArray<int> GetSetBits(ReadOnlySpan<byte> mask, int startValue)
    {
        var builder = ImmutableArray.CreateBuilder<int>();
        for (var index = 0; index < mask.Length * 8; index++)
        {
            if ((mask[index >> 3] & (1 << (index & 7))) != 0)
            {
                builder.Add(startValue + index);
            }
        }

        return builder.ToImmutable();
    }
}
