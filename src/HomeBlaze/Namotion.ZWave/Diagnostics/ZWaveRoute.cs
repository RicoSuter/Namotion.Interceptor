using System.Collections.Immutable;
using Namotion.ZWave.CommandClasses;

namespace Namotion.ZWave.Diagnostics;

/// <summary>
/// A route from the controller to a node: the repeaters in between in order, none for a direct route.
/// </summary>
/// <param name="Repeaters">The node IDs of the repeaters, in the order of the transmission; empty for a direct route, never default.</param>
/// <param name="Speed">The data rate; null when unknown.</param>
public sealed record ZWaveRoute(ImmutableArray<byte> Repeaters, ZWaveRouteSpeed? Speed)
{
    /// <summary>
    /// Gets whether the other route has the same values; the arrays are compared by content.
    /// </summary>
    public bool Equals(ZWaveRoute? other)
        => other is not null
           && Speed == other.Speed
           && ZWaveEquality.ArraysEqual(Repeaters, other.Repeaters);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Speed);
        ZWaveEquality.AddArray(ref hash, Repeaters);
        return hash.ToHashCode();
    }
}
