using System.Collections.Immutable;
using Namotion.ZWave.CommandClasses;

namespace Namotion.ZWave.Diagnostics;

/// <summary>
/// A route from the controller to a node: the repeaters in between in order, none for a direct route.
/// </summary>
/// <param name="Kind">Which route this is.</param>
/// <param name="Repeaters">The node IDs of the repeaters, in the order of the transmission; empty for a direct route.</param>
/// <param name="Speed">The data rate; null when unknown.</param>
public sealed record ZWaveRoute(ZWaveRouteKind Kind, ImmutableArray<byte> Repeaters, ZWaveRouteSpeed? Speed)
{
    /// <summary>Gets the signal strength of each repeater, in the order of <see cref="Repeaters"/>; empty when unknown, otherwise one entry per repeater, null for a repeater without a value.</summary>
    public ImmutableArray<ZWaveRssi?> RepeaterSignalStrengths
    {
        get => field.IsDefault ? [] : field;
        init;
    }

    /// <summary>Gets the hop of a failed transmission: the last node that worked and the first one that did not; null when no hop failed or it is unknown.</summary>
    public (byte LastWorking, byte FirstFailed)? FailedHop { get; init; }

    /// <summary>Gets whether the route has no repeaters.</summary>
    public bool IsDirect => Repeaters.IsDefaultOrEmpty;

    /// <summary>
    /// Gets whether the other route has the same values; the arrays are compared by content.
    /// </summary>
    public bool Equals(ZWaveRoute? other)
        => other is not null
           && Kind == other.Kind
           && Speed == other.Speed
           && FailedHop == other.FailedHop
           && ZWaveEquality.ArraysEqual(Repeaters, other.Repeaters)
           && ZWaveEquality.ArraysEqual(RepeaterSignalStrengths, other.RepeaterSignalStrengths);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Kind);
        hash.Add(Speed);
        hash.Add(FailedHop);
        ZWaveEquality.AddArray(ref hash, Repeaters);
        ZWaveEquality.AddArray(ref hash, RepeaterSignalStrengths);
        return hash.ToHashCode();
    }
}
