using System.Collections.Immutable;

namespace Namotion.ZWave.CommandClasses;

/// <summary>
/// A Multilevel Sensor type with its scales.
/// </summary>
public sealed record ZWaveSensorTypeDefinition(byte Key, string Label, ImmutableArray<ZWaveScale> Scales)
{
    /// <summary>Gets a scale, or null when the type has no such scale.</summary>
    public ZWaveScale? GetScale(int key) => ZWaveScale.Find(Scales, key);
}
