using System.Collections.Immutable;
using System.Numerics;
using Namotion.ZWave.SerialApi;

namespace Namotion.ZWave.Diagnostics;

/// <summary>
/// The frames of the link diagnostics: the transmit report of SendData, the priority route, the routing info and the
/// SerialApiSetup commands that enable the report. Pure encoding and parsing; nothing is sent here.
/// </summary>
internal static class LinkDiagnosticsFrames
{
    private const sbyte RssiNotAvailable = 127;
    private const sbyte RssiMaximumDbm = 10;
    private const sbyte RssiNoSignalDetected = 125;
    private const int PriorityRouteLength = 7;
    private const int NodeBitmaskLength = 29;
    private const byte SetupGetSupportedCommands = 0x01;
    private const byte SetupSetTransmitReport = 0x02;

    /// <summary>The SerialApiSetup request that lists the supported setup commands.</summary>
    public static readonly byte[] GetSupportedSetupCommandsRequest = [SetupGetSupportedCommands];

    /// <summary>The SerialApiSetup request that enables the transmit report in the SendData callback.</summary>
    public static readonly byte[] EnableTransmitReportRequest = [SetupSetTransmitReport, 0xFF];

    /// <summary>
    /// Reads the transmit report of a SendData callback payload (callback ID, status, report). Returns false for a status
    /// other than Ok and NoAck and for a report shorter than <see cref="TransmitReport.MinimumLength"/> bytes and for
    /// a repeater count above <see cref="TransmitReport.MaximumRepeaterCount"/>.
    /// </summary>
    public static bool TryParseTransmitReport(ReadOnlySpan<byte> callbackPayload, out TransmitReport report)
    {
        report = default;
        if (callbackPayload.Length < 2 + TransmitReport.MinimumLength)
        {
            return false;
        }

        var status = (ZWaveTransmitStatus)callbackPayload[1];
        if (status is not (ZWaveTransmitStatus.Ok or ZWaveTransmitStatus.NoAck))
        {
            return false;
        }

        if (callbackPayload[4] > TransmitReport.MaximumRepeaterCount)
        {
            return false;
        }

        report = new TransmitReport(callbackPayload[2..], status == ZWaveTransmitStatus.Ok);
        return true;
    }

    /// <summary>Converts the signed byte of a report; 127 means not available, and 11 to 124 is no valid value, both are null.</summary>
    public static ZWaveRssi? ParseRssi(byte value)
    {
        // A controller cannot receive more than +10 dBm, so a value above it that is no special value is garbage.
        var signed = (sbyte)value;
        return signed is > RssiMaximumDbm and < RssiNoSignalDetected or RssiNotAvailable ? null : new ZWaveRssi(signed);
    }

    /// <summary>Gets the GetPriorityRoute request of a node.</summary>
    public static byte[] GetPriorityRouteRequest(byte nodeId) => [nodeId];

    /// <summary>
    /// Reads a GetPriorityRoute response. Returns true with a null route when the controller knows none; false when the
    /// response is for another node, has an unknown kind or is too short.
    /// </summary>
    public static bool TryParsePriorityRoute(byte[] payload, byte nodeId, out ZWaveRoute? route)
    {
        route = null;
        if (payload.Length < 2 || payload[0] != nodeId)
        {
            return false;
        }

        var kind = payload[1];
        if (kind == 0)
        {
            return true;
        }

        if (payload.Length < PriorityRouteLength || kind is not (1 or 2 or 0x10))
        {
            return false;
        }

        var speed = payload[6] is >= 1 and <= 3 ? (ZWaveRouteSpeed)payload[6] : (ZWaveRouteSpeed?)null;
        route = new ZWaveRoute((ZWaveRouteKind)kind, ReadRepeaters(payload), speed);
        return true;
    }

    private static ImmutableArray<byte> ReadRepeaters(byte[] payload)
    {
        var repeaters = ImmutableArray.CreateBuilder<byte>(4);
        for (var index = 2; index < 6; index++)
        {
            if (payload[index] != 0)
            {
                repeaters.Add(payload[index]);
            }
        }

        return repeaters.DrainToImmutable();
    }

    /// <summary>Gets the GetRoutingInfo request of a node: the neighbors with every node type and without removing bad links.</summary>
    public static byte[] GetRoutingInfoRequest(byte nodeId) => [nodeId, 0x00, 0x00];

    /// <summary>Reads the neighbors of a GetRoutingInfo response, a bitmask of exactly 29 bytes; bit n of byte i is node i * 8 + n + 1.</summary>
    public static bool TryParseNeighbors(byte[] payload, out ImmutableArray<byte> neighbors)
    {
        neighbors = default;
        if (payload.Length != NodeBitmaskLength)
        {
            return false;
        }

        // Sized exactly, so that draining hands over the array without a copy.
        var count = 0;
        foreach (var value in payload)
        {
            count += BitOperations.PopCount(value);
        }

        var builder = ImmutableArray.CreateBuilder<byte>(count);
        for (var index = 0; index < payload.Length; index++)
        {
            for (var bit = 0; bit < 8; bit++)
            {
                var nodeId = index * 8 + bit + 1;
                if ((payload[index] & (1 << bit)) != 0)
                {
                    builder.Add((byte)nodeId);
                }
            }
        }

        neighbors = builder.DrainToImmutable();
        return true;
    }

    /// <summary>
    /// Reads the response to <see cref="GetSupportedSetupCommandsRequest"/>: one byte is a mask of power-of-two command
    /// numbers, a longer response a bitmask from its third byte. A response that starts with 0 says the sub command is
    /// unsupported. Returns false when the response is not an answer to the request.
    /// </summary>
    public static bool TryParseSupportsTransmitReport(byte[] payload, out bool supported)
    {
        supported = false;
        if (payload.Length < 2)
        {
            return false;
        }

        if (payload[0] != SetupGetSupportedCommands)
        {
            return payload[0] == 0;
        }

        // Some 700 series firmware before SDK 7.19.1 shifts this bitmask by one bit, so a stick may refuse the Set it seems
        // to list; the refusal is logged and costs at most the 1 s response timeout.
        supported = payload.Length == 2
            ? (payload[1] & SetupSetTransmitReport) != 0
            : (payload[2] & (1 << (SetupSetTransmitReport - 1))) != 0;
        return true;
    }

    /// <summary>Gets whether the response to <see cref="EnableTransmitReportRequest"/> says the report is enabled.</summary>
    public static bool IsTransmitReportEnabled(byte[] payload) => payload.Length >= 2 && payload[0] == SetupSetTransmitReport && payload[1] != 0;
}
