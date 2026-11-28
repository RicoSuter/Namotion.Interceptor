namespace Namotion.ZWave.SerialApi;

internal static class FunctionId
{
    public const byte GetSerialApiInitData = 0x02;
    public const byte ApplicationCommandHandler = 0x04;
    public const byte GetControllerCapabilities = 0x05;
    public const byte GetSerialApiCapabilities = 0x07;
    public const byte SendData = 0x13;
    public const byte GetControllerVersion = 0x15;
    public const byte SendDataAbort = 0x16;
    public const byte GetControllerId = 0x20;
    public const byte GetNodeProtocolInfo = 0x41;
    public const byte ApplicationUpdate = 0x49;
    public const byte RequestNodeInfo = 0x60;
    public const byte ApplicationCommandHandlerBridge = 0xA8;

    /// <summary>
    /// Whether the controller sends frames of this function on its own; they go to the unsolicited frames, also when they
    /// answer the transaction in flight.
    /// </summary>
    public static bool IsUnsolicited(byte function) =>
        function is ApplicationCommandHandler or ApplicationCommandHandlerBridge or ApplicationUpdate;
}
