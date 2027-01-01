using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Namotion.ZWave.Network;
using Namotion.ZWave.SerialApi;

namespace Namotion.ZWave.Diagnostics;

/// <summary>
/// The link statistics of one node in the current connection. The On methods are called only on the dispatch loop; the
/// changes they make before a queued <see cref="ZWaveController.LinkStatisticsChanged"/> runs raise it once.
/// <see cref="Snapshot"/> may be read from any thread and is consistent across its values.
/// </summary>
internal sealed class NodeLinkState
{
    private const int NoTransmitStatus = -1;
    private const int NoSignalStrength = int.MinValue;
    private const int NoFailedHop = 0;
    private const long NoReadTime = -1;

    private readonly ZWaveNetwork _network;
    // Reused for every event of the node, so that raising one allocates nothing; the arguments carry only the node.
    private readonly ZWaveLinkStatisticsChangedEventArgs _changedArgs;
    private readonly Action _raiseChanged;
    private int _isChangePending;

    // A sequence lock with the dispatch loop as its only writer: odd while an On method writes the fields below, so that
    // a reader on another thread retries instead of mixing the values of two changes.
    private int _version;

    private long _transmitCount;
    private long _transmitFailureCount;
    private long _commandFailureCount;
    private long _responseTimeoutCount;
    private long _receivedCount;
    private long _receiveErrorCount;
    private int _lastTransmitStatus = NoTransmitStatus;
    private int _signalStrength = NoSignalStrength;

    // The last working node in the high byte, the first failed one in the low byte; both are never 0 in a failed hop.
    private int _lastFailedHop = NoFailedHop;
    private ZWaveRoute? _route;
    private byte[]? _neighbors;
    private long _lastReadUtcTicks = NoReadTime;

    public NodeLinkState(ZWaveNetwork network, ZWaveNode node)
    {
        _network = network;
        _changedArgs = new ZWaveLinkStatisticsChangedEventArgs(node);
        _raiseChanged = RaiseChanged;
    }

    /// <summary>Gets the current statistics, all of them from the same change.</summary>
    public ZWaveLinkStatistics Snapshot
    {
        get
        {
            var spinWait = default(SpinWait);
            while (true)
            {
                var version = Volatile.Read(ref _version);
                if ((version & 1) == 0)
                {
                    var statistics = Read();
                    if (Volatile.Read(ref _version) == version)
                    {
                        return statistics;
                    }
                }

                spinWait.SpinOnce();
            }
        }
    }

    /// <summary>
    /// Counts a transmission attempt the controller accepted: <see cref="ZWaveTransmitStatus.Ok"/> as a transmit, every
    /// other status as a transmit failure. A report updates the route and the failed hop and, when it has the
    /// acknowledgment's signal strength, the average.
    /// </summary>
    public void OnTransmitted(SendDataResult result)
    {
        // Allocated before the write begins, so that nothing between BeginWrite and EndWrite can throw.
        var route = result.Report is { } report ? report.ToRoute(_route) : _route;
        var status = result.TransmitStatus;
        BeginWrite();
        if (status == ZWaveTransmitStatus.Ok)
        {
            Increment(ref _transmitCount);
        }
        else
        {
            Increment(ref _transmitFailureCount);
        }

        Volatile.Write(ref _lastTransmitStatus, (int)status);
        if (result.Report is { } value)
        {
            Volatile.Write(ref _route, route);
            Volatile.Write(ref _lastFailedHop, value.FailedHop is var (lastWorking, firstFailed) ? (lastWorking << 8) | firstFailed : NoFailedHop);

            if (value.AckRssi is { } rssi)
            {
                Volatile.Write(ref _signalStrength, Average(_signalStrength, rssi));
            }
        }

        EndWrite();
        OnChanged();
    }

    /// <summary>Counts a command that failed after all attempts.</summary>
    public void OnCommandFailed()
    {
        BeginWrite();
        Increment(ref _commandFailureCount);
        EndWrite();
        OnChanged();
    }

    /// <summary>Counts an acknowledged Get that got no report.</summary>
    public void OnResponseTimeout()
    {
        BeginWrite();
        Increment(ref _responseTimeoutCount);
        EndWrite();
        OnChanged();
    }

    /// <summary>Counts a received command, and a receive error when it was malformed.</summary>
    public void OnReceived(bool isMalformed)
    {
        BeginWrite();
        Increment(ref _receivedCount);
        if (isMalformed)
        {
            Increment(ref _receiveErrorCount);
        }

        EndWrite();
        OnChanged();
    }

    /// <summary>Sets the route read from the controller, null when it knows none, and the time of the read.</summary>
    public void OnRouteRead(ZWaveRoute? route, DateTimeOffset time)
    {
        BeginWrite();
        Volatile.Write(ref _route, route);
        Volatile.Write(ref _lastReadUtcTicks, time.UtcTicks);
        EndWrite();
        OnChanged();
    }

    /// <summary>Sets the neighbors read from the controller and the time of the read.</summary>
    public void OnNeighborsRead(ImmutableArray<byte> neighbors, DateTimeOffset time)
    {
        BeginWrite();
        Volatile.Write(ref _neighbors, ImmutableCollectionsMarshal.AsArray(neighbors));
        Volatile.Write(ref _lastReadUtcTicks, time.UtcTicks);
        EndWrite();
        OnChanged();
    }

    // Only the dispatch loop writes, so the plain reads of its own fields are current. The volatile writes keep the field
    // writes between the two version writes, where a reader sees the odd version or a changed one.
    private void BeginWrite() => Volatile.Write(ref _version, _version + 1);

    private void EndWrite() => Volatile.Write(ref _version, _version + 1);

    private static void Increment(ref long counter) => Volatile.Write(ref counter, counter + 1);

    // The reads are volatile, so that none of them moves after the second read of the version.
    private ZWaveLinkStatistics Read()
    {
        var lastTransmitStatus = Volatile.Read(ref _lastTransmitStatus);
        var signalStrength = Volatile.Read(ref _signalStrength);
        var lastFailedHop = Volatile.Read(ref _lastFailedHop);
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
            lastFailedHop == NoFailedHop ? null : ((byte)(lastFailedHop >> 8), (byte)lastFailedHop),
            neighbors is null ? null : ImmutableCollectionsMarshal.AsImmutableArray(neighbors),
            lastReadUtcTicks == NoReadTime ? null : new DateTimeOffset(lastReadUtcTicks, TimeSpan.Zero));
    }

    private static int Average(int current, ZWaveRssi rssi)
    {
        if (current == NoSignalStrength || rssi.Dbm is not { } dbm || new ZWaveRssi((sbyte)current).Dbm is not { } average)
        {
            return rssi.Value;
        }

        return (int)Math.Round(average * 0.75 + dbm * 0.25);
    }

    // Queues one raise unless one is queued already. Does nothing once the network stopped.
    private void OnChanged()
    {
        if (Interlocked.Exchange(ref _isChangePending, 1) == 0)
        {
            _network.TryPost(_raiseChanged);
        }
    }

    private void RaiseChanged()
    {
        // Cleared before the handlers run, so that a change they cause raises another event.
        Volatile.Write(ref _isChangePending, 0);
        _network.Controller.OnLinkStatisticsChanged(_changedArgs);
    }
}
