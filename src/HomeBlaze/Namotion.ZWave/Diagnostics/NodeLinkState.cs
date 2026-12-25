using System.Collections.Immutable;
using System.Runtime.InteropServices;

namespace Namotion.ZWave.Diagnostics;

/// <summary>
/// The link statistics of one node in the current connection. The On methods are called only on the dispatch loop, and
/// each calls the changed callback once; <see cref="Snapshot"/> may be read from any thread.
/// </summary>
/// <param name="onChanged">Called on the dispatch loop after each change.</param>
internal sealed class NodeLinkState(Action onChanged)
{
    private const int NoTransmitStatus = -1;
    private const int NoSignalStrength = int.MinValue;
    private const long NoReadTime = -1;

    private long _transmitCount;
    private long _transmitFailureCount;
    private long _commandFailureCount;
    private long _responseTimeoutCount;
    private long _receivedCount;
    private long _receiveErrorCount;
    private int _lastTransmitStatus = NoTransmitStatus;
    private int _signalStrength = NoSignalStrength;
    private ZWaveRoute? _route;
    private byte[]? _neighbors;
    private long _lastReadUtcTicks = NoReadTime;

    /// <summary>
    /// Gets the current statistics. Read while the dispatch loop changes them, the values may come from consecutive changes.
    /// </summary>
    public ZWaveLinkStatistics Snapshot
    {
        get
        {
            var lastTransmitStatus = Volatile.Read(ref _lastTransmitStatus);
            var signalStrength = Volatile.Read(ref _signalStrength);
            var neighbors = Volatile.Read(ref _neighbors);
            var lastReadUtcTicks = Volatile.Read(ref _lastReadUtcTicks);
            return new ZWaveLinkStatistics(
                Volatile.Read(ref _transmitCount),
                Volatile.Read(ref _transmitFailureCount),
                Volatile.Read(ref _commandFailureCount),
                Volatile.Read(ref _responseTimeoutCount),
                Volatile.Read(ref _receivedCount),
                Volatile.Read(ref _receiveErrorCount),
                lastTransmitStatus == NoTransmitStatus ? null : (ZWaveTransmitStatus)lastTransmitStatus,
                signalStrength == NoSignalStrength ? null : new ZWaveRssi((sbyte)signalStrength),
                Volatile.Read(ref _route),
                neighbors is null ? null : ImmutableCollectionsMarshal.AsImmutableArray(neighbors),
                lastReadUtcTicks == NoReadTime ? null : new DateTimeOffset(lastReadUtcTicks, TimeSpan.Zero));
        }
    }

    /// <summary>
    /// Counts a transmission attempt: <see cref="ZWaveTransmitStatus.Ok"/> as a transmit, every other status as a transmit
    /// failure. A report updates the route and, when it has the acknowledgment's signal strength, the average.
    /// </summary>
    public void OnTransmitted(ZWaveTransmitStatus status, TransmitReport? report)
    {
        if (status == ZWaveTransmitStatus.Ok)
        {
            Increment(ref _transmitCount);
        }
        else
        {
            Increment(ref _transmitFailureCount);
        }

        Volatile.Write(ref _lastTransmitStatus, (int)status);
        if (report is { } value)
        {
            var route = value.ToRoute(_route);
            if (!ReferenceEquals(route, _route))
            {
                Volatile.Write(ref _route, route);
            }

            if (value.AckRssi is { } rssi)
            {
                Volatile.Write(ref _signalStrength, Average(_signalStrength, rssi));
            }
        }

        onChanged();
    }

    /// <summary>Counts a command that failed after all attempts.</summary>
    public void OnCommandFailed()
    {
        Increment(ref _commandFailureCount);
        onChanged();
    }

    /// <summary>Counts an acknowledged Get that got no report.</summary>
    public void OnResponseTimeout()
    {
        Increment(ref _responseTimeoutCount);
        onChanged();
    }

    /// <summary>Counts a received command, and a receive error when it was malformed.</summary>
    public void OnReceived(bool isMalformed)
    {
        Increment(ref _receivedCount);
        if (isMalformed)
        {
            Increment(ref _receiveErrorCount);
        }

        onChanged();
    }

    /// <summary>Sets the route read from the controller, null when it knows none, and the time of the read.</summary>
    public void OnRouteRead(ZWaveRoute? route, DateTimeOffset time)
    {
        Volatile.Write(ref _route, route);
        Volatile.Write(ref _lastReadUtcTicks, time.UtcTicks);
        onChanged();
    }

    /// <summary>Sets the neighbors read from the controller and the time of the read.</summary>
    public void OnNeighborsRead(ImmutableArray<byte> neighbors, DateTimeOffset time)
    {
        Volatile.Write(ref _neighbors, ImmutableCollectionsMarshal.AsArray(neighbors));
        Volatile.Write(ref _lastReadUtcTicks, time.UtcTicks);
        onChanged();
    }

    // Only the dispatch loop writes, so the plain read of the own field is current; the volatile write publishes the long
    // without tearing to readers on other threads.
    private static void Increment(ref long counter) => Volatile.Write(ref counter, counter + 1);

    private static int Average(int current, ZWaveRssi rssi)
    {
        if (current == NoSignalStrength || rssi.Dbm is not { } dbm || new ZWaveRssi((sbyte)current).Dbm is not { } average)
        {
            return rssi.Value;
        }

        return (int)Math.Round(average * 0.75 + dbm * 0.25);
    }
}
