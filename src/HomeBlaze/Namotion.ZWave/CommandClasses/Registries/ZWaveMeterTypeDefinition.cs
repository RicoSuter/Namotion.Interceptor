using System.Collections.Immutable;

namespace Namotion.ZWave.CommandClasses;

/// <summary>
/// A Meter type with its scales.
/// </summary>
public sealed record ZWaveMeterTypeDefinition(byte Key, string Name, ImmutableArray<ZWaveScale> Scales)
{
    /// <summary>Gets a scale (0 to 6, or 7 plus Scale 2), or null when the type has no such scale.</summary>
    public ZWaveScale? GetScale(int key) => ZWaveScale.Find(Scales, key);
}
