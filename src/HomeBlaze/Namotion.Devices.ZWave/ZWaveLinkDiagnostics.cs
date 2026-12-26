using System.Collections.Immutable;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor.Attributes;
using Namotion.ZWave;
using Namotion.ZWave.Diagnostics;

namespace Namotion.Devices.ZWave;

/// <summary>
/// The link between the stick and a node: transmission counts, signal strength, route and neighbors. The counts are
/// totals since HomeBlaze started while link diagnostics are read, across reconnects of the stick; they are not saved.
/// </summary>
[InterceptorSubject]
public partial class ZWaveLinkDiagnostics : ITitleProvider
{
    private readonly ZWaveHub _hub;

    // Written and read only under the hub's dispatch lock. The bases are the totals of the previous connections; the last
    // statistics are those of the current connection.
    private long _transmitBase;
    private long _transmitFailureBase;
    private long _commandFailureBase;
    private long _responseTimeoutBase;
    private long _receivedBase;
    private long _receiveErrorBase;
    private ZWaveLinkStatistics _last;

    // Whether the current connection had a route; until then the route of the previous connection is kept.
    private bool _hasRoute;

    // The route and neighbor instances of the current connection whose writes completed. Set only after the writes, so that
    // an observer that throws makes the next statistics with the same instance write them again.
    private bool _isRouteApplied;
    private ZWaveRoute? _appliedRoute;
    private ImmutableArray<byte>? _appliedNeighbors;

    internal ZWaveLinkDiagnostics(ZWaveHub hub)
    {
        _hub = hub;
        TransmitCount = null;
        TransmitFailureCount = null;
        CommandFailureCount = null;
        ResponseTimeoutCount = null;
        ReceivedCount = null;
        ReceiveErrorCount = null;
        LastTransmitStatus = null;
        Rssi = null;
        RepeaterNodeIds = null;
        NeighborNodeIds = null;
        RouteSpeed = null;
        FailedHop = null;
        LastReadTime = null;
    }

    /// <summary>Gets the acknowledged transmission attempts to the node.</summary>
    [State(Position = 100, IsCumulative = true, IsHistorized = false)]
    public partial long? TransmitCount { get; internal set; }

    /// <summary>Gets the transmission attempts to the node that failed, such as for a missing acknowledgment.</summary>
    [State(Position = 101, IsCumulative = true)]
    public partial long? TransmitFailureCount { get; internal set; }

    /// <summary>Gets the commands to the node that failed after all attempts.</summary>
    [State(Position = 102, IsCumulative = true)]
    public partial long? CommandFailureCount { get; internal set; }

    /// <summary>Gets the acknowledged Get commands the node did not answer.</summary>
    [State(Position = 103, IsCumulative = true)]
    public partial long? ResponseTimeoutCount { get; internal set; }

    /// <summary>Gets the commands received from the node.</summary>
    [State(Position = 104, IsCumulative = true, IsHistorized = false)]
    public partial long? ReceivedCount { get; internal set; }

    /// <summary>Gets the malformed commands received from the node.</summary>
    [State(Position = 105, IsCumulative = true)]
    public partial long? ReceiveErrorCount { get; internal set; }

    /// <summary>Gets the status of the last transmission to the node; null before the first one.</summary>
    [State(Position = 106, IsDiscrete = true, IsHistorized = false)]
    public partial ZWaveTransmitStatus? LastTransmitStatus { get; internal set; }

    /// <summary>Gets the signal strength of the last transmissions in dBm; null when unknown, saturated or no signal was detected.</summary>
    [Derived]
    [State(Position = 107, Unit = StateUnit.DecibelMilliwatt, IsHistorized = false)]
    public int? SignalStrength => Rssi?.Dbm;

    /// <summary>Gets the signal strength as text, such as "-71 dBm" or "Receiver saturated"; null when unknown.</summary>
    [Derived]
    [State(Position = 108, IsHistorized = false)]
    public string? SignalStrengthText => Rssi?.ToString();

    /// <summary>Gets the node IDs of the repeaters of the last known route in order; empty for a direct route, null when unknown.</summary>
    [State(Position = 109, IsHistorized = false)]
    public partial int[]? RepeaterNodeIds { get; internal set; }

    /// <summary>Gets the node IDs of the node's neighbors; empty when it has none, null when unknown.</summary>
    [State(Position = 110, IsHistorized = false)]
    public partial int[]? NeighborNodeIds { get; internal set; }

    /// <summary>Gets the data rate of the last known route, such as "100 kbit/s"; null when unknown.</summary>
    [State(Position = 111, IsHistorized = false)]
    public partial string? RouteSpeed { get; internal set; }

    /// <summary>Gets the hop of the last known route that failed, such as "between node 3 and node 7"; null when none failed or it is unknown.</summary>
    [State(Position = 112, IsHistorized = false)]
    public partial string? FailedHop { get; internal set; }

    /// <summary>Gets when the route or the neighbors were last read; null when never.</summary>
    [State(Position = 113, IsHistorized = false)]
    public partial DateTimeOffset? LastReadTime { get; internal set; }

    /// <summary>
    /// Gets the repeaters of the last known route by name, such as "via Hallway Plug (3), Node 7 (hidden)", or "Direct";
    /// null when unknown.
    /// </summary>
    [Derived]
    [State(Position = 114)]
    public string? Route => RepeaterNodeIds switch
    {
        null => null,
        [] => "Direct",
        var repeaters => "via " + JoinNodeNames(repeaters)
    };

    /// <summary>Gets the neighbors of the node by name, such as "Controller, Hallway Plug (3)", or "None"; null when unknown.</summary>
    [Derived]
    [State(Position = 115, IsHistorized = false)]
    public string? Neighbors => NeighborNodeIds switch
    {
        null => null,
        [] => "None",
        var neighbors => JoinNodeNames(neighbors)
    };

    /// <inheritdoc />
    [Derived]
    public string? Title => "Link";

    // Tracked, so that the derived signal strength properties change.
    internal partial ZWaveRssi? Rssi { get; set; }

    /// <summary>
    /// Binds to the statistics of a new connection, whose counts start at 0: the last counts of the previous connection are
    /// added to the totals.
    /// </summary>
    internal void Bind(ZWaveLinkStatistics statistics)
    {
        _transmitBase += _last.TransmitCount;
        _transmitFailureBase += _last.TransmitFailureCount;
        _commandFailureBase += _last.CommandFailureCount;
        _responseTimeoutBase += _last.ResponseTimeoutCount;
        _receivedBase += _last.ReceivedCount;
        _receiveErrorBase += _last.ReceiveErrorCount;
        _last = default;
        _hasRoute = false;
        _isRouteApplied = false;
        _appliedRoute = null;
        _appliedNeighbors = null;
        Apply(statistics);
    }

    /// <summary>Takes the statistics of the current connection.</summary>
    internal void Apply(ZWaveLinkStatistics statistics)
    {
        // Taken before the properties are written, so that an observer that throws leaves the totals consistent.
        _last = statistics;
        TransmitCount = _transmitBase + statistics.TransmitCount;
        TransmitFailureCount = _transmitFailureBase + statistics.TransmitFailureCount;
        CommandFailureCount = _commandFailureBase + statistics.CommandFailureCount;
        ResponseTimeoutCount = _responseTimeoutBase + statistics.ResponseTimeoutCount;
        ReceivedCount = _receivedBase + statistics.ReceivedCount;
        ReceiveErrorCount = _receiveErrorBase + statistics.ReceiveErrorCount;
        LastTransmitStatus = statistics.LastTransmitStatus;

        // Until a new connection knows a value, the previous one is kept, so that a reconnect does not blank the route or
        // write a null row to its history; a route read that times out or is not supported leaves it unknown. Within a
        // connection, only the route goes back to null, when a read finds none after it had one. The library replaces the
        // route and the neighbors only when they change, so an instance already written needs no comparison; after Bind,
        // the content is compared.
        if (statistics.SignalStrength is { } signalStrength)
        {
            Rssi = signalStrength;
        }

        _hasRoute |= statistics.Route is not null;
        if (_hasRoute && (!_isRouteApplied || !ReferenceEquals(statistics.Route, _appliedRoute)))
        {
            ApplyRoute(statistics.Route);
            _appliedRoute = statistics.Route;
            _isRouteApplied = true;
        }

        if (statistics.Neighbors is { } neighbors && neighbors != _appliedNeighbors)
        {
            if (!ContentEquals(NeighborNodeIds, neighbors))
            {
                NeighborNodeIds = ToNodeIds(neighbors);
            }

            _appliedNeighbors = neighbors;
        }

        if (statistics.LastReadTime is { } readTime)
        {
            LastReadTime = readTime;
        }
    }

    // A new array only when the content changed, so that an unchanged route raises no change per command.
    private void ApplyRoute(ZWaveRoute? route)
    {
        if (!ContentEquals(RepeaterNodeIds, route?.Repeaters))
        {
            RepeaterNodeIds = route is null ? null : ToNodeIds(route.Repeaters);
        }

        RouteSpeed = FormatSpeed(route?.Speed);
        FailedHop = route?.FailedHop is var (lastWorking, firstFailed) ? $"between node {lastWorking} and node {firstFailed}" : null;
    }

    private string JoinNodeNames(int[] nodeIds)
    {
        var names = new string[nodeIds.Length];
        for (var index = 0; index < nodeIds.Length; index++)
        {
            names[index] = _hub.GetNodeName(nodeIds[index]);
        }

        return string.Join(", ", names);
    }

    private static string? FormatSpeed(ZWaveRouteSpeed? speed) => speed switch
    {
        ZWaveRouteSpeed.Speed9600 => "9.6 kbit/s",
        ZWaveRouteSpeed.Speed40K => "40 kbit/s",
        ZWaveRouteSpeed.Speed100K => "100 kbit/s",
        _ => null
    };

    private static bool ContentEquals(int[]? current, ImmutableArray<byte>? nodeIds)
    {
        if (current is null || nodeIds is not { } value)
        {
            return current is null && nodeIds is null;
        }

        if (current.Length != (value.IsDefault ? 0 : value.Length))
        {
            return false;
        }

        for (var index = 0; index < current.Length; index++)
        {
            if (current[index] != value[index])
            {
                return false;
            }
        }

        return true;
    }

    private static int[] ToNodeIds(ImmutableArray<byte> nodeIds)
    {
        if (nodeIds.IsDefaultOrEmpty)
        {
            return [];
        }

        return [.. nodeIds];
    }
}
