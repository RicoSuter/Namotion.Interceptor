using Namotion.ZWave.SerialApi;

namespace Namotion.ZWave.Tests.Testing.Simulation;

/// <summary>What the simulated controller waits for. The mode stays on when the host disconnects.</summary>
internal enum SimulatedControllerMode
{
    Idle,
    Adding,
    Removing
}

/// <summary>
/// The add and remove modes of the simulated controller, RemoveFailedNode, IsFailedNode and the SUC return route. Only a
/// start of AddNodeToNetwork or RemoveNodeFromNetwork turns its mode on, and only a STOP of the same function turns it off.
/// By default a start reports LEARN_READY and a STOP with a callback ID is answered with DONE; a test sends every other
/// callback and changes the controller's node list itself, so what happens to a device is separate from what is reported.
/// Set a property before the host sends the request it applies to.
/// </summary>
internal sealed class SimulatedNetworkManagement(FakeZWaveStick stick)
{
    public const byte LearnReady = 1;
    public const byte NodeFound = 2;
    public const byte EndNode = 3;
    public const byte Controller = 4;
    public const byte ProtocolDone = 5;
    public const byte Done = 6;
    public const byte Failed = 7;

    private const byte StopMode = 5;
    private const byte ModeMask = 0x0F;

    private readonly Lock _lock = new();
    private SimulatedControllerMode _mode;
    private byte _function;
    private byte _startCallbackId;
    private byte _stopCallbackId;
    private byte _failedRemovalCallbackId;
    private byte _nodeId;

    /// <summary>The mode the controller is in.</summary>
    public SimulatedControllerMode Mode
    {
        get { lock (_lock) { return _mode; } }
    }

    /// <summary>The callback ID of the last start.</summary>
    public byte StartCallbackId
    {
        get { lock (_lock) { return _startCallbackId; } }
    }

    /// <summary>The callback ID of the last STOP that had one.</summary>
    public byte StopCallbackId
    {
        get { lock (_lock) { return _stopCallbackId; } }
    }

    /// <summary>Whether a start reports LEARN_READY at once.</summary>
    public bool ReportsReady { get; set; } = true;

    /// <summary>The status that answers a STOP with a callback ID, or null for no answer.</summary>
    public byte? StopAnswer { get; set; } = Done;

    /// <summary>Whether a STOP turns the mode off.</summary>
    public bool StopEndsMode { get; set; } = true;

    /// <summary>The response of RemoveFailedNode (0 is accepted), or null for no response.</summary>
    public byte? FailedRemovalResponse { get; set; } = 0;

    /// <summary>The callback status RemoveFailedNode reports at once, or null when the test sends the callback.</summary>
    public byte? FailedRemovalStatus { get; set; }

    /// <summary>The nodes on the controller's failed list.</summary>
    public HashSet<byte> FailedNodeIds { get; } = [];

    /// <summary>The response of AssignSucReturnRoute and DeleteSucReturnRoute (0 is refused).</summary>
    public byte ReturnRouteResponse { get; set; } = 1;

    /// <summary>The callback status of AssignSucReturnRoute and DeleteSucReturnRoute, or null for no callback.</summary>
    public byte? ReturnRouteStatus { get; set; } = 0;

    /// <summary>Whether the callback of a return route names the other one of the two functions.</summary>
    public bool SwapsReturnRouteFunctions { get; set; }

    /// <summary>Sends a progress callback of the last start, such as <see cref="NodeFound"/>.</summary>
    public void SendProgress(byte status, params byte[] data)
    {
        byte function;
        byte callbackId;
        lock (_lock)
        {
            function = _function;
            callbackId = _startCallbackId;
        }

        SendCallback(function, callbackId, status, data);
    }

    /// <summary>
    /// Reports the node ID of the found device with its node information: as the assigned ID while adding, and as the
    /// removed one while removing. A later STOP with a callback ID is answered with it.
    /// </summary>
    public void SendNodeId(byte nodeId, bool isController = false)
    {
        lock (_lock)
        {
            _nodeId = nodeId;
        }

        SendProgress(isController ? Controller : EndNode, nodeId, 4, 0x04, 0x10, 0x01, 0x25);
    }

    /// <summary>Sends any callback, such as one with the ID of an older operation.</summary>
    public void SendCallback(byte function, byte callbackId, byte status, params byte[] data) =>
        stick.SendFrame(FrameType.Request, function, [callbackId, status, .. data]);

    /// <summary>Sends the callback of the last RemoveFailedNode.</summary>
    public void SendFailedRemovalCallback(byte status)
    {
        byte callbackId;
        lock (_lock)
        {
            callbackId = _failedRemovalCallbackId;
        }

        SendCallback(FunctionId.RemoveFailedNode, callbackId, status);
    }

    /// <summary>Under the stick's lock: answers a request of network management; null for any other.</summary>
    internal List<byte[]>? Handle(DataFrame request)
    {
        lock (_lock)
        {
            return request.Function switch
            {
                FunctionId.AddNodeToNetwork or FunctionId.RemoveNodeFromNetwork => HandleMode(request),
                FunctionId.RemoveFailedNode => HandleFailedRemoval(request),
                FunctionId.IsFailedNode => [Response(request, FailedNodeIds.Contains(request.Payload[0]) ? (byte)1 : (byte)0)],
                FunctionId.AssignSucReturnRoute or FunctionId.DeleteSucReturnRoute => HandleReturnRoute(request),
                _ => null
            };
        }
    }

    // Both functions have no response.
    private List<byte[]> HandleMode(DataFrame request)
    {
        var mode = request.Function == FunctionId.AddNodeToNetwork ? SimulatedControllerMode.Adding : SimulatedControllerMode.Removing;
        var callbackId = request.Payload[1];
        if ((request.Payload[0] & ModeMask) != StopMode)
        {
            _mode = mode;
            _function = request.Function;
            _startCallbackId = callbackId;
            _nodeId = 0;
            return ReportsReady ? [Callback(request.Function, callbackId, LearnReady)] : [];
        }

        if (_mode == mode && StopEndsMode)
        {
            _mode = SimulatedControllerMode.Idle;
        }

        if (callbackId == 0)
        {
            return [];
        }

        _stopCallbackId = callbackId;
        return StopAnswer is { } status ? [Callback(request.Function, callbackId, status, _nodeId)] : [];
    }

    private List<byte[]> HandleFailedRemoval(DataFrame request)
    {
        _failedRemovalCallbackId = request.Payload[1];
        var frames = new List<byte[]>();
        if (FailedRemovalResponse is { } response)
        {
            frames.Add(Response(request, response));
        }

        if (FailedRemovalResponse is null or 0 && FailedRemovalStatus is { } status)
        {
            frames.Add(Callback(request.Function, _failedRemovalCallbackId, status));
        }

        return frames;
    }

    private List<byte[]> HandleReturnRoute(DataFrame request)
    {
        var frames = new List<byte[]> { Response(request, ReturnRouteResponse) };
        if (ReturnRouteResponse != 0 && ReturnRouteStatus is { } status)
        {
            var other = request.Function == FunctionId.AssignSucReturnRoute ? FunctionId.DeleteSucReturnRoute : FunctionId.AssignSucReturnRoute;
            frames.Add(Callback(SwapsReturnRouteFunctions ? other : request.Function, request.Payload[1], status));
        }

        return frames;
    }

    private static byte[] Response(DataFrame request, byte value) => FrameEncoder.Encode(FrameType.Response, request.Function, [value]);

    private static byte[] Callback(byte function, byte callbackId, byte status, params byte[] data) =>
        FrameEncoder.Encode(FrameType.Request, function, [callbackId, status, .. data]);
}
