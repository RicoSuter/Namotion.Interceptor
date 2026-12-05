namespace Namotion.ZWave.SerialApi;

/// <summary>The statuses of the callbacks of AddNodeToNetwork (0x4A) and RemoveNodeFromNetwork (0x4B).</summary>
internal static class NetworkManagementStatus
{
    /// <summary>The controller is ready to find a device.</summary>
    public const byte LearnReady = 1;

    /// <summary>A device answered, and the controller talks to it.</summary>
    public const byte NodeFound = 2;

    /// <summary>The node ID of the device, which is an end node.</summary>
    public const byte EndNode = 3;

    /// <summary>The node ID of the device, which is a controller.</summary>
    public const byte Controller = 4;

    /// <summary>
    /// While adding, PROTOCOL_DONE: only the STOP is missing. While removing, a reserved status some controllers answer a
    /// STOP with.
    /// </summary>
    public const byte ProtocolDone = 5;

    public const byte Done = 6;

    public const byte Failed = 7;
}

/// <summary>
/// The payloads of AddNodeToNetwork and RemoveNodeFromNetwork, which have no response, and of their callbacks: the callback
/// ID, the status and, with a node, its ID and node information.
/// </summary>
internal static class NetworkManagementFrames
{
    public const byte MaximumNodeId = 232;

    // Any node, and STOP, each with high power and network-wide, as zwave-js sends them.
    private const byte StartMode = 0xC1;
    private const byte StopMode = 0xC5;

    // The length counts the basic, generic and specific device class and the command classes.
    private const byte MinimumNodeInformationLength = 4;

    /// <summary>The request that makes the controller wait for any device.</summary>
    public static byte[] Start(byte callbackId) => [StartMode, callbackId];

    /// <summary>The request that makes the controller stop waiting; it gets a callback only with an ID other than 0.</summary>
    public static byte[] Stop(byte callbackId) => [StopMode, callbackId];

    /// <summary>The supported functions that have a mode to stop.</summary>
    public static IEnumerable<byte> GetStoppableFunctions(SerialApiCapabilities capabilities) =>
        new[] { FunctionId.AddNodeToNetwork, FunctionId.RemoveNodeFromNetwork }.Where(capabilities.Supports);

    /// <summary>
    /// Reads the node ID of a callback that assigns it. Fails for an ID that is not 1 to 232, for node information without
    /// its three device classes and a command class, and for one that is cut off.
    /// </summary>
    public static bool TryParseAssignedNodeId(byte[] payload, out byte nodeId)
    {
        nodeId = GetNodeId(payload);
        return nodeId is >= 1 and <= MaximumNodeId
            && payload is [_, _, _, >= MinimumNodeInformationLength and var length, .. var information]
            && information.Length >= length;
    }

    /// <summary>Gets the node ID of a callback, or 0 when it has none.</summary>
    public static byte GetNodeId(byte[] payload) => payload.Length > 2 ? payload[2] : (byte)0;
}
