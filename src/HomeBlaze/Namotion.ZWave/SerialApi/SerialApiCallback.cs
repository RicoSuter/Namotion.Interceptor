namespace Namotion.ZWave.SerialApi;

/// <summary>
/// The callback a request expects after its response: the request frame the controller sends when the operation has
/// finished. Only the transaction in flight accepts a callback, and only after its ACK unless it
/// <see cref="IsAwaitedWithoutResponse"/>.
/// </summary>
internal sealed class SerialApiCallback
{
    private readonly Func<DataFrame, byte, bool> _matches;

    private SerialApiCallback(bool usesCallbackId, bool abortsSendData, Func<DataFrame, byte, bool> matches)
    {
        UsesCallbackId = usesCallbackId;
        AbortsSendData = abortsSendData;
        _matches = matches;
    }

    /// <summary>
    /// The transmit report of SendData: function 0x13 with the request's callback ID as its first payload byte and the
    /// transmit status as its second.
    /// </summary>
    public static SerialApiCallback SendData { get; } = new(
        usesCallbackId: true,
        abortsSendData: true,
        static (frame, callbackId) => frame.Function == FunctionId.SendData && frame.Payload.Length >= 2 && frame.Payload[0] == callbackId);

    /// <summary>
    /// The answer to RequestNodeInfo: ApplicationUpdate with the node information of the requested node, or the update
    /// that the request failed, which names no node.
    /// </summary>
    public static SerialApiCallback NodeInfo(byte nodeId) => new(
        usesCallbackId: false,
        abortsSendData: false,
        (frame, _) => frame.Function == FunctionId.ApplicationUpdate && AnswersNodeInfoRequest(frame.Payload, nodeId));

    /// <summary>
    /// The result of RemoveFailedNode: function 0x61 with the given callback ID, which the caller put into the request, and
    /// the status. Unlike the other responses, 0 says that the removal started. A missing response does not say that it did
    /// not, so the callback is still awaited then.
    /// </summary>
    public static SerialApiCallback FailedNodeRemoval(byte callbackId, TimeSpan timeout) => new(
        usesCallbackId: false,
        abortsSendData: false,
        (frame, _) => frame.Function == FunctionId.RemoveFailedNode && frame.Payload.Length >= 2 && frame.Payload[0] == callbackId)
    {
        Timeout = timeout,
        IsAcceptedByZero = true,
        IsAwaitedWithoutResponse = true
    };

    /// <summary>
    /// The result of AssignSucReturnRoute and DeleteSucReturnRoute: the request's callback ID and the transmit status. The
    /// function can be either of the two, as some 500 series controllers report a failure with the wrong one.
    /// </summary>
    public static SerialApiCallback SucReturnRoute { get; } = new(
        usesCallbackId: true,
        abortsSendData: false,
        static (frame, callbackId) => frame.Function is FunctionId.AssignSucReturnRoute or FunctionId.DeleteSucReturnRoute
            && frame.Payload.Length >= 2 && frame.Payload[0] == callbackId);

    /// <summary>
    /// The SendDataAbort request frame, written for a callback that <see cref="AbortsSendData"/>; it has no response
    /// and no callback.
    /// </summary>
    public static ReadOnlyMemory<byte> SendDataAbortFrame { get; } = FrameEncoder.Encode(FrameType.Request, FunctionId.SendDataAbort, []);

    /// <summary>
    /// Whether the driver assigns the request a rolling callback ID (1 to 255) and appends it as the last payload byte.
    /// </summary>
    public bool UsesCallbackId { get; }

    /// <summary>
    /// Whether SendDataAbort is written when <see cref="ZWaveControllerOptions.SendDataAbortTimeout"/> passes, the response
    /// times out or the caller cancels while the callback is awaited.
    /// </summary>
    public bool AbortsSendData { get; }

    /// <summary>How long the callback may take, or null for <see cref="ZWaveControllerOptions.CallbackTimeout"/>.</summary>
    public TimeSpan? Timeout { get; private init; }

    /// <summary>
    /// Whether the callback is awaited also when the ACK or the response is missing, as the controller may have accepted the
    /// request.
    /// </summary>
    public bool IsAwaitedWithoutResponse { get; private init; }

    /// <summary>
    /// Whether the request frame is this callback of the request with the given callback ID (0 when it has none).
    /// </summary>
    public bool Matches(DataFrame frame, byte callbackId) => _matches(frame, callbackId);

    private static bool AnswersNodeInfoRequest(byte[] payload, byte nodeId) => payload switch
    {
        [ApplicationUpdateType.NodeInfoRequestFailed, ..] => true,
        [ApplicationUpdateType.NodeInfoReceived, var updatedNodeId, ..] => updatedNodeId == nodeId,
        _ => false
    };

    /// <summary>
    /// Whether the response says the controller accepted the request, so that its callback follows: a first payload byte
    /// other than 0, and 0 for <see cref="FailedNodeRemoval"/>.
    /// </summary>
    public bool IsAccepted(DataFrame response) => response.Payload is [var result, ..] && (result == 0) == IsAcceptedByZero;

    /// <summary>
    /// Whether a callback that <see cref="SendData"/> or <see cref="SucReturnRoute"/> matched reports that the node
    /// acknowledged the frame.
    /// </summary>
    public static bool IsTransmitted(DataFrame callback) => callback.Payload[1] == (byte)ZWaveTransmitStatus.Ok;

    private bool IsAcceptedByZero { get; init; }
}
