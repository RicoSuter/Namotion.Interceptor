using System.Collections.Immutable;
using Namotion.ZWave.CommandClasses;

namespace Namotion.ZWave.Diagnostics;

/// <summary>
/// A snapshot of the link between the controller and a node: transmission counts of the current connection, the last
/// known signal strength, route and neighbors.
/// </summary>
/// <param name="TransmitCount">The acknowledged transmission attempts.</param>
/// <param name="TransmitFailureCount">The transmission attempts that failed (no acknowledgment, failure, no route, controller not idle).</param>
/// <param name="CommandFailureCount">The commands that failed after all attempts.</param>
/// <param name="ResponseTimeoutCount">The acknowledged Get commands that got no report.</param>
/// <param name="ReceivedCount">The commands received from the node, including unknown and unsupported ones.</param>
/// <param name="ReceiveErrorCount">The received commands that were malformed.</param>
/// <param name="LastTransmitStatus">The status of the last transmission; null before the first one.</param>
/// <param name="SignalStrength">The averaged signal strength of the last transmissions; null when unknown.</param>
/// <param name="Route">The last known route; null when unknown.</param>
/// <param name="LastFailedHop">
/// The hop at which the last transmission with a transmit report failed: the last node that worked and the first one that
/// did not; null when that report states none, and before the first report.
/// </param>
/// <param name="Neighbors">The node IDs of the neighbors the node reported; null when unknown.</param>
/// <param name="LastReadTime">When the route or the neighbors were last read; null when never.</param>
public readonly record struct ZWaveLinkStatistics(
    long TransmitCount,
    long TransmitFailureCount,
    long CommandFailureCount,
    long ResponseTimeoutCount,
    long ReceivedCount,
    long ReceiveErrorCount,
    ZWaveTransmitStatus? LastTransmitStatus,
    ZWaveRssi? SignalStrength,
    ZWaveRoute? Route,
    (byte LastWorking, byte FirstFailed)? LastFailedHop,
    ImmutableArray<byte>? Neighbors,
    DateTimeOffset? LastReadTime)
{
    /// <summary>Gets whether the other statistics have the same values; the neighbors are compared by content.</summary>
    public bool Equals(ZWaveLinkStatistics other)
        => (TransmitCount, TransmitFailureCount, CommandFailureCount, ResponseTimeoutCount, ReceivedCount, ReceiveErrorCount)
           == (other.TransmitCount, other.TransmitFailureCount, other.CommandFailureCount, other.ResponseTimeoutCount, other.ReceivedCount, other.ReceiveErrorCount)
           && (LastTransmitStatus, SignalStrength, LastFailedHop, LastReadTime) == (other.LastTransmitStatus, other.SignalStrength, other.LastFailedHop, other.LastReadTime)
           && Equals(Route, other.Route)
           && ZWaveEquality.ArraysEqual(Neighbors, other.Neighbors);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(TransmitCount);
        hash.Add(TransmitFailureCount);
        hash.Add(CommandFailureCount);
        hash.Add(ResponseTimeoutCount);
        hash.Add(ReceivedCount);
        hash.Add(ReceiveErrorCount);
        hash.Add(LastTransmitStatus);
        hash.Add(SignalStrength);
        hash.Add(Route);
        hash.Add(LastFailedHop);
        ZWaveEquality.AddArray(ref hash, Neighbors);
        hash.Add(LastReadTime);
        return hash.ToHashCode();
    }
}
