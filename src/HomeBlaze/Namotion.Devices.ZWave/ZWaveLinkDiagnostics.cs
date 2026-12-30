using System.Collections.Immutable;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor.Attributes;
using Namotion.ZWave;
using Namotion.ZWave.Diagnostics;

namespace Namotion.Devices.ZWave;

/// <summary>
/// The link between the stick and a node: transmission counts, signal strength, route and neighbors. The counts are
/// totals across reconnects of the stick and are not saved: they start at 0 with each new link, which a device gets when
/// it is created and when link diagnostics are turned on again.
/// </summary>
[InterceptorSubject]
public partial class ZWaveLinkDiagnostics : ITitleProvider, IIconProvider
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
        FailedHopNodeIds = null;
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

    /// <summary>Gets the status of the last transmission to the node, also of a previous connection; null before the first one.</summary>
    [State(Position = 106, IsDiscrete = true, IsHistorized = false)]
    public partial ZWaveTransmitStatus? LastTransmitStatus { get; internal set; }

    /// <summary>
    /// Gets the status of the last transmission to the node as text, such as "Acknowledged" or "No acknowledgment"; null
    /// before the first one.
    /// </summary>
    [Derived]
    [State(Position = 107, IsHistorized = false)]
    public string? LastTransmitStatusText => LastTransmitStatus switch
    {
        null => null,
        ZWaveTransmitStatus.Ok => "Acknowledged",
        ZWaveTransmitStatus.NoAck => "No acknowledgment",
        ZWaveTransmitStatus.Fail => "Transmission failed",
        ZWaveTransmitStatus.NotIdle => "Stick busy",
        ZWaveTransmitStatus.NoRoute => "No route",
        { } status => status.ToString()
    };

    /// <summary>Gets the signal strength of the last transmissions in dBm; null when unknown, saturated or no signal was detected.</summary>
    [Derived]
    [State(Position = 108, Unit = StateUnit.DecibelMilliwatt, IsHistorized = false)]
    public int? SignalStrength => Rssi?.Dbm;

    /// <summary>Gets the signal strength as text, such as "-71 dBm" or "Receiver saturated"; null when unknown.</summary>
    [Derived]
    [State(Position = 109, IsHistorized = false)]
    public string? SignalStrengthText => Rssi?.ToString();

    /// <summary>Gets the node IDs of the repeaters of the last known route in order; empty for a direct route, null when unknown.</summary>
    [State(Position = 110, IsHistorized = false)]
    public partial int[]? RepeaterNodeIds { get; internal set; }

    /// <summary>Gets the node IDs of the node's neighbors; empty when it has none, null when unknown.</summary>
    [State(Position = 111, IsHistorized = false)]
    public partial int[]? NeighborNodeIds { get; internal set; }

    /// <summary>Gets the data rate of the last known route, such as "100 kbit/s"; null when unknown.</summary>
    [State(Position = 112, IsHistorized = false)]
    public partial string? RouteSpeed { get; internal set; }

    /// <summary>
    /// Gets the hop at which the last transmission with a transmit report failed by name, such as "between Hallway Plug (3)
    /// and Node 7 (hidden)"; null when that transmission failed at no hop, and when the stick sends no transmit reports.
    /// </summary>
    [Derived]
    [State(Position = 113, IsHistorized = false)]
    public string? FailedHop => FailedHopNodeIds is var (lastWorking, firstFailed)
        ? $"between {_hub.GetNodeName(lastWorking)} and {_hub.GetNodeName(firstFailed)}"
        : null;

    /// <summary>Gets when the route or the neighbors were last read; null when never.</summary>
    [State(Position = 114, IsHistorized = false)]
    public partial DateTimeOffset? LastReadTime { get; internal set; }

    /// <summary>
    /// Gets the repeaters of the last known route by name, such as "via Hallway Plug (3), Node 7 (hidden)", or "Direct";
    /// null when unknown.
    /// </summary>
    [Derived]
    [State(Position = 115)]
    public string? Route => RepeaterNodeIds switch
    {
        null => null,
        [] => "Direct",
        var repeaters => "via " + JoinNodeNames(repeaters)
    };

    /// <summary>Gets the neighbors of the node by name, such as "Controller, Hallway Plug (3)", or "None"; null when unknown.</summary>
    [Derived]
    [State(Position = 116, IsHistorized = false)]
    public string? Neighbors => NeighborNodeIds switch
    {
        null => null,
        [] => "None",
        var neighbors => JoinNodeNames(neighbors)
    };

    /// <inheritdoc />
    [Derived]
    public string? Title => "Link";

    /// <inheritdoc />
    [Derived]
    public string IconName => "Route";

    // Tracked, so that the derived signal strength properties change.
    internal partial ZWaveRssi? Rssi { get; set; }

    // The last working and the first failed node of the failed hop; tracked, so that the derived text changes.
    internal partial (byte LastWorking, byte FirstFailed)? FailedHopNodeIds { get; set; }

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

        // Until a new connection knows a value, the previous one is kept, so that a reconnect does not blank the route or
        // write a null row to its history; a route read that times out or is not supported leaves it unknown. Within a
        // connection, only the route goes back to null, when a read finds none after it had one.
        if (statistics.LastTransmitStatus is { } lastTransmitStatus)
        {
            LastTransmitStatus = lastTransmitStatus;
        }

        if (statistics.SignalStrength is { } signalStrength)
        {
            Rssi = signalStrength;
        }

        // The failed hop comes with a transmit report, which always has a route, so it is kept with the route.
        _hasRoute |= statistics.Route is not null;
        if (_hasRoute)
        {
            ApplyRoute(statistics.Route);
            FailedHopNodeIds = statistics.LastFailedHop;
        }
        if (statistics.Neighbors is { } neighbors && !ContentEquals(NeighborNodeIds, neighbors))
        {
            NeighborNodeIds = ToNodeIds(neighbors);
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

        if (current.Length != value.Length)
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

    private static int[] ToNodeIds(ImmutableArray<byte> nodeIds) => [.. nodeIds];
}
