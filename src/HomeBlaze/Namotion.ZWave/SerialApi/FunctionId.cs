namespace Namotion.ZWave.SerialApi;

internal static class FunctionId
{
    public const byte GetSerialApiInitData = 0x02;
    public const byte ApplicationCommandHandler = 0x04;
    public const byte GetControllerCapabilities = 0x05;
    public const byte GetSerialApiCapabilities = 0x07;
    public const byte SerialApiSetup = 0x0B;
    public const byte SendData = 0x13;
    public const byte GetControllerVersion = 0x15;
    public const byte SendDataAbort = 0x16;
    public const byte GetControllerId = 0x20;
    public const byte GetNodeProtocolInfo = 0x41;
    public const byte ApplicationUpdate = 0x49;
    public const byte AddNodeToNetwork = 0x4A;
    public const byte RemoveNodeFromNetwork = 0x4B;
    public const byte AssignSucReturnRoute = 0x51;
    public const byte DeleteSucReturnRoute = 0x55;
    public const byte RequestNodeInfo = 0x60;
    public const byte RemoveFailedNode = 0x61;
    public const byte IsFailedNode = 0x62;
    public const byte GetRoutingInfo = 0x80;
    public const byte GetPriorityRoute = 0x92;
    public const byte ApplicationCommandHandlerBridge = 0xA8;

    /// <summary>
    /// Whether the controller sends frames of this function on its own or, for AddNodeToNetwork and RemoveNodeFromNetwork,
    /// as callbacks that follow a request over minutes; they go to the unsolicited frames, also when they answer the
    /// transaction in flight.
    /// </summary>
    public static bool IsUnsolicited(byte function) => function switch
    {
        ApplicationCommandHandler or ApplicationCommandHandlerBridge or ApplicationUpdate => true,
        AddNodeToNetwork or RemoveNodeFromNetwork => true,
        _ => false
    };
}
