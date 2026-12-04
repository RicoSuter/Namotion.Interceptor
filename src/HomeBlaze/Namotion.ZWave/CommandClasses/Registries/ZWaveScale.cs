using System.Collections.Immutable;

namespace Namotion.ZWave.CommandClasses;

/// <summary>
/// A scale of a reading, such as of a sensor or meter type or a thermostat setpoint.
/// </summary>
/// <param name="Key">The scale number as reported.</param>
/// <param name="Label">The name of the scale, such as "Celsius".</param>
/// <param name="Unit">The unit symbol, such as "°C", or null for a dimensionless scale.</param>
public sealed record ZWaveScale(byte Key, string Label, string? Unit)
{
    internal static ZWaveScale? Find(ImmutableArray<ZWaveScale> scales, int key)
    {
        foreach (var scale in scales)
        {
            if (scale.Key == key)
            {
                return scale;
            }
        }

        return null;
    }
}
