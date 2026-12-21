using System.Diagnostics.CodeAnalysis;
using Namotion.ZWave.CommandClasses;

namespace Namotion.ZWave.SerialApi;

/// <summary>
/// The node information frame a node sent through ApplicationUpdate.
/// </summary>
internal readonly record struct NodeInformation(byte NodeId, byte BasicDeviceClass, byte GenericDeviceClass, byte SpecificDeviceClass, ZWaveCommandClassList CommandClasses);

/// <summary>
/// The update types of ApplicationUpdate (0x49) that answer RequestNodeInfo.
/// </summary>
internal static class ApplicationUpdateType
{
    public const byte NodeInfoReceived = 0x84;
    public const byte NodeInfoRequestFailed = 0x81;
}

/// <summary>
/// Parsers of the request frames the controller sends on its own and of GetNodeProtocolInfo. They never throw.
/// </summary>
internal static class ApplicationFrames
{
    /// <summary>
    /// Reads the source node and the command of ApplicationCommandHandler (0x04) or its bridge variant (0xA8).
    /// </summary>
    public static bool TryParseApplicationCommand(DataFrame frame, out byte sourceNodeId, out ReadOnlyMemory<byte> command)
    {
        // The bridge variant has the destination node before the source node.
        var sourceOffset = frame.Function == FunctionId.ApplicationCommandHandlerBridge ? 2 : 1;
        var payload = frame.Payload;
        sourceNodeId = 0;
        command = default;
        if (payload.Length < sourceOffset + 2 || payload.Length < sourceOffset + 2 + payload[sourceOffset + 1])
        {
            return false;
        }

        sourceNodeId = payload[sourceOffset];
        command = payload.AsMemory(sourceOffset + 2, payload[sourceOffset + 1]);
        return true;
    }

    /// <summary>
    /// Reads the node information of an ApplicationUpdate payload with the update type NodeInfoReceived.
    /// </summary>
    public static bool TryParseNodeInformation(ReadOnlySpan<byte> payload, out NodeInformation nodeInformation)
    {
        nodeInformation = default;
        if (payload.Length < 3 || payload[0] != ApplicationUpdateType.NodeInfoReceived)
        {
            return false;
        }

        // The length counts from the basic device class to the end; basic, generic and specific are mandatory.
        var length = payload[2];
        if (length < 3 || payload.Length < 3 + length)
        {
            return false;
        }

        var information = payload.Slice(3, length);
        nodeInformation = new NodeInformation(payload[1], information[0], information[1], information[2], ZWaveCommandClassList.Parse(information[3..]));
        return true;
    }

    /// <summary>
    /// Reads a GetNodeProtocolInfo response. Fails for a payload shorter than its flags promise and for generic device
    /// class 0, with which the controller says it has no such node.
    /// </summary>
    public static bool TryParseProtocolInfo(ReadOnlySpan<byte> payload, [NotNullWhen(true)] out ZWaveProtocolInfo? protocolInfo)
    {
        protocolInfo = null;
        if (payload.Length < 5)
        {
            return false;
        }

        var capability = payload[0];
        var security = payload[1];
        var hasSpecificDeviceClass = (security & 0x04) != 0;
        if (payload[4] == 0 || (hasSpecificDeviceClass && payload.Length < 6))
        {
            return false;
        }

        protocolInfo = new ZWaveProtocolInfo(
            IsListening: (capability & 0x80) != 0,
            IsFrequentListening: (security & 0x60) != 0,
            IsRouting: (capability & 0x40) != 0,
            ProtocolVersion: (byte)(capability & 0x07),
            SupportsSecurity: (security & 0x01) != 0,
            SupportsBeaming: (security & 0x10) != 0,
            IsController: (security & 0x0A) == 0x02,
            BasicDeviceClass: payload[3],
            GenericDeviceClass: payload[4],
            SpecificDeviceClass: hasSpecificDeviceClass ? payload[5] : (byte)0);
        return true;
    }
}
