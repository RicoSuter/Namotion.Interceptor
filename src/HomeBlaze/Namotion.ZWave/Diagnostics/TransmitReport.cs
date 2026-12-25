using System.Collections.Immutable;
using System.Runtime.InteropServices;

namespace Namotion.ZWave.Diagnostics;

/// <summary>
/// The transmit report of a SendData callback: how the transmission travelled. Holds no heap objects; the repeaters
/// are fixed fields, and <see cref="ToRoute"/> allocates only when the route changed.
/// </summary>
internal readonly struct TransmitReport
{
    private readonly byte _repeater0;
    private readonly byte _repeater1;
    private readonly byte _repeater2;
    private readonly byte _repeater3;
    private readonly ZWaveRssi? _repeaterRssi0;
    private readonly ZWaveRssi? _repeaterRssi1;
    private readonly ZWaveRssi? _repeaterRssi2;
    private readonly ZWaveRssi? _repeaterRssi3;

    /// <summary>
    /// Reads a report that has been checked to be at least <see cref="MinimumLength"/> bytes long.
    /// </summary>
    /// <param name="report">The report bytes, starting after the callback ID and the transmit status.</param>
    /// <param name="isAcknowledged">Whether the transmission was acknowledged; the acknowledgment fields are read only then.</param>
    public TransmitReport(ReadOnlySpan<byte> report, bool isAcknowledged)
    {
        Ticks = (ushort)((report[0] << 8) | report[1]);
        RepeaterCount = (byte)Math.Min((int)report[2], MaximumRepeaterCount);
        HasRepeaterSignalStrengths = isAcknowledged;
        AckRssi = ReadRssi(isAcknowledged, report[3]);
        Speed = ReadSpeed(report[15]);
        FailedHop = ReadFailedHop(report);
        _repeater0 = report[11];
        _repeater1 = report[12];
        _repeater2 = report[13];
        _repeater3 = report[14];
        _repeaterRssi0 = ReadRssi(isAcknowledged, report[4]);
        _repeaterRssi1 = ReadRssi(isAcknowledged, report[5]);
        _repeaterRssi2 = ReadRssi(isAcknowledged, report[6]);
        _repeaterRssi3 = ReadRssi(isAcknowledged, report[7]);
    }

    /// <summary>The shortest report that is read: everything up to the routing attempts.</summary>
    public const int MinimumLength = 17;

    private const int MaximumRepeaterCount = 4;

    /// <summary>Gets the duration of the transmission in units of 10 ms.</summary>
    public ushort Ticks { get; }

    /// <summary>Gets the number of repeaters, 0 to 4.</summary>
    public byte RepeaterCount { get; }

    /// <summary>Gets the signal strength of the acknowledgment; null when unavailable or not read (no acknowledgment).</summary>
    public ZWaveRssi? AckRssi { get; }

    /// <summary>Gets whether the repeater signal strengths were read; false after a transmission without acknowledgment.</summary>
    public bool HasRepeaterSignalStrengths { get; }

    /// <summary>Gets the data rate; null when the report states none.</summary>
    public ZWaveRouteSpeed? Speed { get; }

    /// <summary>Gets the failed hop; null when the report has none.</summary>
    public (byte LastWorking, byte FirstFailed)? FailedHop { get; }

    /// <summary>
    /// Returns <paramref name="current"/> when it describes the same route, otherwise a new route of the kind
    /// <see cref="ZWaveRouteKind.LastTransmission"/>.
    /// </summary>
    public ZWaveRoute ToRoute(ZWaveRoute? current)
        => current is not null && Matches(current) ? current : CreateRoute();

    private ZWaveRoute CreateRoute()
    {
        var repeaters = Allocate<byte>(RepeaterCount);
        var signalStrengths = Allocate<ZWaveRssi?>(HasRepeaterSignalStrengths ? RepeaterCount : 0);
        for (var index = 0; index < repeaters.Length; index++)
        {
            repeaters[index] = GetRepeater(index);
        }

        for (var index = 0; index < signalStrengths.Length; index++)
        {
            signalStrengths[index] = GetRepeaterRssi(index);
        }

        return new ZWaveRoute(ZWaveRouteKind.LastTransmission, ImmutableCollectionsMarshal.AsImmutableArray(repeaters), Speed)
        {
            RepeaterSignalStrengths = ImmutableCollectionsMarshal.AsImmutableArray(signalStrengths),
            FailedHop = FailedHop
        };
    }

    private static T[] Allocate<T>(int length) => length == 0 ? [] : new T[length];

    private static ZWaveRssi? ReadRssi(bool isRead, byte value) => isRead ? LinkDiagnosticsFrames.ParseRssi(value) : null;

    private static ZWaveRouteSpeed? ReadSpeed(byte value) => (value & 0x07) is >= 1 and <= 3 ? (ZWaveRouteSpeed)(value & 0x07) : null;

    private static (byte LastWorking, byte FirstFailed)? ReadFailedHop(ReadOnlySpan<byte> report)
        => report.Length > 18 && report[17] != 0 && report[18] != 0 ? (report[17], report[18]) : null;

    private bool Matches(ZWaveRoute route)
    {
        if (route.Kind != ZWaveRouteKind.LastTransmission || route.Speed != Speed || route.FailedHop != FailedHop)
        {
            return false;
        }

        return MatchesRepeaters(route);
    }

    private bool MatchesRepeaters(ZWaveRoute route)
    {
        if (route.Repeaters.Length != RepeaterCount || route.RepeaterSignalStrengths.Length != (HasRepeaterSignalStrengths ? RepeaterCount : 0))
        {
            return false;
        }

        for (var index = 0; index < RepeaterCount; index++)
        {
            if (route.Repeaters[index] != GetRepeater(index)
                || (HasRepeaterSignalStrengths && route.RepeaterSignalStrengths[index] != GetRepeaterRssi(index)))
            {
                return false;
            }
        }

        return true;
    }

    private byte GetRepeater(int index) => index switch
    {
        0 => _repeater0,
        1 => _repeater1,
        2 => _repeater2,
        _ => _repeater3
    };

    private ZWaveRssi? GetRepeaterRssi(int index) => index switch
    {
        0 => _repeaterRssi0,
        1 => _repeaterRssi1,
        2 => _repeaterRssi2,
        _ => _repeaterRssi3
    };
}
