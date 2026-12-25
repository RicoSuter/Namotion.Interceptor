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

    /// <summary>
    /// Reads a report that has been checked to be at least <see cref="MinimumLength"/> bytes long and to state at most
    /// <see cref="MaximumRepeaterCount"/> repeaters.
    /// </summary>
    /// <param name="report">The report bytes, starting after the callback ID and the transmit status.</param>
    /// <param name="isAcknowledged">Whether the transmission was acknowledged; the acknowledgment signal strength is read only then.</param>
    public TransmitReport(ReadOnlySpan<byte> report, bool isAcknowledged)
    {
        Ticks = (ushort)((report[0] << 8) | report[1]);
        RepeaterCount = report[2];
        AckRssi = ReadRssi(isAcknowledged, report[3]);
        Speed = ReadSpeed(report[15]);
        FailedHop = ReadFailedHop(report);
        _repeater0 = report[11];
        _repeater1 = report[12];
        _repeater2 = report[13];
        _repeater3 = report[14];
    }

    /// <summary>The shortest report that is read: everything up to the routing attempts.</summary>
    public const int MinimumLength = 17;

    /// <summary>The most repeaters a route has.</summary>
    public const int MaximumRepeaterCount = 4;

    /// <summary>Gets the duration of the transmission in units of 10 ms.</summary>
    public ushort Ticks { get; }

    /// <summary>Gets the number of repeaters, 0 to 4.</summary>
    public byte RepeaterCount { get; }

    /// <summary>Gets the signal strength of the acknowledgment; null when unavailable or not read (no acknowledgment).</summary>
    public ZWaveRssi? AckRssi { get; }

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
        for (var index = 0; index < repeaters.Length; index++)
        {
            repeaters[index] = GetRepeater(index);
        }

        return new ZWaveRoute(ZWaveRouteKind.LastTransmission, ImmutableCollectionsMarshal.AsImmutableArray(repeaters), Speed)
        {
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

        if (route.Repeaters.Length != RepeaterCount)
        {
            return false;
        }

        for (var index = 0; index < RepeaterCount; index++)
        {
            if (route.Repeaters[index] != GetRepeater(index))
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
}
