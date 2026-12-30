using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Testing;
using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.SerialApi;
using Namotion.ZWave.Transport;

namespace Namotion.ZWave.Tests.Testing.Simulation;

/// <summary>
/// An in-process 500-series Serial API controller with home ID 0xC0FFEE01 and own node ID 1, and scripted nodes. It
/// answers the startup requests, GetNodeProtocolInfo, SendData (response, callback with the node's transmit status, then
/// the node's answers as ApplicationCommandHandler frames), RequestNodeInfo (ApplicationUpdate), SendDataAbort, the
/// link diagnostics (SerialApiSetup, GetPriorityRoute and GetRoutingInfo), and <see cref="Management"/> answers the requests
/// that add and remove nodes. It lists every function unless a test calls <see cref="Unlist"/>. Its node list changes only
/// when a test changes it.
/// </summary>
internal sealed class SimulatedController : IZWaveTransport
{
    public const uint HomeId = 0xC0FFEE01;
    public const byte OwnNodeId = 1;

    private static readonly TimeSpan SendToSleepDelay = TimeSpan.FromMilliseconds(250);
    private static readonly byte[] ControllerProtocolInfo = [0xD3, 0x16, 0x01, 0x02, 0x02, 0x01];
    private static readonly byte[] UnknownNodeProtocolInfo = [0, 0, 0, 0, 0, 0];

    private readonly Lock _lock = new();
    private readonly ConcurrentDictionary<byte, SimulatedNode> _nodes;
    private readonly SortedSet<byte> _networkNodeIds;
    private readonly byte[] _functionBitmask = Enumerable.Repeat((byte)0xFF, 32).ToArray();
    private SimulatedAnswer _priorityRouteAnswer;
    private SimulatedAnswer _routingInfoAnswer;
    private SimulatedAnswer _setupAnswer;
    private byte[]? _transmitReport;
    private int _invalidNodeLists;
    private int _rejectedSendData;
    private int _rejectedRequestNodeInfo;

    public SimulatedController(params SimulatedNode[] nodes)
    {
        _nodes = new ConcurrentDictionary<byte, SimulatedNode>(nodes.ToDictionary(node => node.NodeId));
        _networkNodeIds = [OwnNodeId, .. nodes.Select(node => node.NodeId)];
        Stick = new FakeZWaveStick { RequestHandler = HandleRequest, AcknowledgementHandler = Acknowledge };
        Management = new SimulatedNetworkManagement(Stick);
        Stick.SetResponse(FunctionId.GetControllerVersion, [.. "Z-Wave 4.54"u8, 0x00, 0x01]);
        Stick.SetResponse(FunctionId.GetControllerId, 0xC0, 0xFF, 0xEE, 0x01, OwnNodeId);
        Stick.SetResponse(FunctionId.GetSerialApiCapabilities, GetCapabilities());
        Stick.SetResponse(FunctionId.GetControllerCapabilities, 0x1C);
    }

    public FakeZWaveStick Stick { get; }

    /// <summary>The modes and requests that add and remove nodes.</summary>
    public SimulatedNetworkManagement Management { get; }

    /// <summary>
    /// The devices by node ID. A device whose node ID the controller does not list still answers on its ID, such as one
    /// that was removed as failed and gets power again.
    /// </summary>
    public IReadOnlyDictionary<byte, SimulatedNode> Nodes => _nodes;

    /// <summary>The number of following node list requests the controller answers with an invalid response.</summary>
    public int InvalidNodeLists
    {
        get { lock (_lock) { return _invalidNodeLists; } }
        set { lock (_lock) { _invalidNodeLists = value; } }
    }

    public TimerRecordingTimeProvider Time { get; } = new();

    /// <summary>The number of following SendData requests the controller answers with "not accepted".</summary>
    public int RejectedSendData
    {
        get { lock (_lock) { return _rejectedSendData; } }
        set { lock (_lock) { _rejectedSendData = value; } }
    }

    /// <summary>The number of following RequestNodeInfo requests the controller answers with "not accepted".</summary>
    public int RejectedRequestNodeInfo
    {
        get { lock (_lock) { return _rejectedRequestNodeInfo; } }
        set { lock (_lock) { _rejectedRequestNodeInfo = value; } }
    }

    /// <summary>
    /// GetNodeProtocolInfo responses that replace the node's own protocol info, as from a controller whose memory disagrees
    /// with the node.
    /// </summary>
    public ConcurrentDictionary<byte, byte[]> ProtocolInfoOverrides { get; } = new();

    /// <summary>
    /// GetPriorityRoute responses by node ID that replace the default, <c>[node, 1, 0, 0, 0, 0, 3]</c>: the last working
    /// route, direct, at 100 kbit/s.
    /// </summary>
    public ConcurrentDictionary<byte, byte[]> PriorityRoutes { get; } = new();

    /// <summary>The neighbors by node ID that replace the default for GetRoutingInfo: every node of the node list but the asked one.</summary>
    public ConcurrentDictionary<byte, byte[]> Neighbors { get; } = new();

    /// <summary>GetRoutingInfo responses by node ID that replace the node bitmask built from <see cref="Neighbors"/>.</summary>
    public ConcurrentDictionary<byte, byte[]> RoutingInfoResponses { get; } = new();

    /// <summary>How the controller answers GetPriorityRoute.</summary>
    public SimulatedAnswer PriorityRouteAnswer
    {
        get { lock (_lock) { return _priorityRouteAnswer; } }
        set { lock (_lock) { _priorityRouteAnswer = value; } }
    }

    /// <summary>How the controller answers GetRoutingInfo.</summary>
    public SimulatedAnswer RoutingInfoAnswer
    {
        get { lock (_lock) { return _routingInfoAnswer; } }
        set { lock (_lock) { _routingInfoAnswer = value; } }
    }

    /// <summary>How the controller answers SerialApiSetup.</summary>
    public SimulatedAnswer SetupAnswer
    {
        get { lock (_lock) { return _setupAnswer; } }
        set { lock (_lock) { _setupAnswer = value; } }
    }

    /// <summary>
    /// The transmit report, the bytes after the callback ID and the status, of every SendData callback. When set, the
    /// controller lists the transmit report in SerialApiSetup and enables it; otherwise it answers every SerialApiSetup
    /// command with "unsupported" and its callbacks have no report.
    /// </summary>
    public byte[]? TransmitReport
    {
        get { lock (_lock) { return _transmitReport; } }
        set { lock (_lock) { _transmitReport = value; } }
    }

    /// <summary>
    /// A <see cref="TransmitReport"/> of 30 ms at 100 kbit/s with the given acknowledgment signal strength and at most four
    /// repeaters, and no repeater signal strength.
    /// </summary>
    public static byte[] CreateTransmitReport(byte ackRssi, params byte[] repeaters)
    {
        var routeRepeaters = new byte[4];
        repeaters.CopyTo(routeRepeaters, 0);
        return
        [
            0x00, 0x03, // Transmit ticks.
            (byte)repeaters.Length,
            ackRssi,
            0x7F, 0x7F, 0x7F, 0x7F, // Repeater RSSI: not available.
            0x00, // ACK channel.
            0x00, // TX channel.
            0x03, // Routing scheme: last working route.
            .. routeRepeaters,
            0x03, // Route speed.
            0x01 // Routing attempts.
        ];
    }

    /// <summary>A report like <see cref="CreateTransmitReport(byte, byte[])"/> that also states a failed hop.</summary>
    public static byte[] CreateTransmitReport(byte ackRssi, (byte LastWorking, byte FirstFailed) failedHop, params byte[] repeaters) =>
        [.. CreateTransmitReport(ackRssi, repeaters), failedHop.LastWorking, failedHop.FirstFailed];

    /// <summary>Removes functions from the functions the controller lists; a host sees it at its next connect.</summary>
    public void Unlist(params byte[] functions)
    {
        byte[] capabilities;
        lock (_lock)
        {
            foreach (var function in functions)
            {
                _functionBitmask[(function - 1) / 8] &= (byte)~(1 << ((function - 1) % 8));
            }

            capabilities = GetCapabilities();
        }

        // Outside the lock: the stick calls the request handler under its own lock, and the handler takes this one.
        Stick.SetResponse(FunctionId.GetSerialApiCapabilities, capabilities);
    }

    public ValueTask<Stream> OpenAsync(CancellationToken cancellationToken) => Stick.OpenAsync(cancellationToken);

    /// <summary>Starts a driver on the simulator's clock and waits until its startup NAK was written.</summary>
    public Task<SerialApiDriver> StartDriverAsync() => Stick.StartDriverAsync(Time);

    /// <summary>Connects a controller on the simulator's clock, which advances only when a test advances it.</summary>
    public Task<ZWaveController> ConnectAsync(ZWaveControllerOptions? options = null, ILoggerFactory? loggerFactory = null) =>
        ZWaveController.ConnectAsync(this, (options ?? new ZWaveControllerOptions()) with { TimeProvider = Time }, loggerFactory);

    /// <summary>
    /// Connects like <see cref="ConnectAsync"/> with <see cref="ZWaveControllerOptions.ReadLinkDiagnostics"/> on, and with
    /// <see cref="ZWaveControllerOptions.StopNetworkManagementOnConnect"/>, without which transmit reports are not enabled.
    /// </summary>
    public Task<ZWaveController> ConnectWithLinkDiagnosticsAsync(ZWaveControllerOptions? options = null, ILoggerFactory? loggerFactory = null) =>
        ConnectAsync((options ?? new ZWaveControllerOptions()) with { ReadLinkDiagnostics = true, StopNetworkManagementOnConnect = true }, loggerFactory);

    /// <summary>
    /// Replaces the node list the controller has in its memory by its own node and the given ones. Neither a device nor a
    /// connected host learns about it, so a connected host sees it only when it reads the list again.
    /// </summary>
    public void SetNetworkNodes(params byte[] nodeIds)
    {
        lock (_lock)
        {
            _networkNodeIds.Clear();
            _networkNodeIds.UnionWith([OwnNodeId, .. nodeIds]);
        }
    }

    /// <summary>Adds a node ID to the node list, as the controller does when it adds a device.</summary>
    public void AddNetworkNode(byte nodeId)
    {
        lock (_lock)
        {
            _networkNodeIds.Add(nodeId);
        }
    }

    /// <summary>Removes a node ID from the node list, as the controller does when it removes a device.</summary>
    public void RemoveNetworkNode(byte nodeId)
    {
        lock (_lock)
        {
            _networkNodeIds.Remove(nodeId);
        }
    }

    /// <summary>Adds a device, or replaces the one with the same node ID by another physical device.</summary>
    public void SetNode(SimulatedNode node) => _nodes[node.NodeId] = node;

    /// <summary>Wakes a sleeping node up: it becomes reachable and sends a Wake Up Notification.</summary>
    public void WakeUp(byte nodeId)
    {
        Nodes[nodeId].IsAwake = true;
        SendCommand(nodeId, new WakeUpNotification());
    }

    /// <summary>
    /// Advances the clock until an awake node was sent to sleep, by the default send-to-sleep delay for each delay that
    /// starts: the nudge that ends an interview's or a refresh's hold on the node can end a delay that just started, and
    /// the host then starts another one.
    /// </summary>
    public Task AdvanceUntilAsleepAsync(ZWaveNode node) =>
        AsyncTestHelpers.WaitUntilAsync(() =>
        {
            if (Time.Timers.Any(timer => timer.DueTime == SendToSleepDelay && timer.StartedAt + timer.DueTime > Time.Elapsed))
            {
                Time.Advance(SendToSleepDelay);
            }

            return node.Status == ZWaveNodeStatus.Asleep;
        });

    /// <summary>Sends a command from a node to the host, from an endpoint, optionally supervised and in CRC-16.</summary>
    public void SendCommand(byte nodeId, IZWaveCommand command, byte endpoint = 0, byte? supervisionSessionId = null, bool crc16 = false)
    {
        var bytes = Encode(command, endpoint);
        if (supervisionSessionId is { } sessionId)
        {
            bytes = new SupervisionGet { SessionId = sessionId, StatusUpdates = false, EncapsulatedCommandBytes = bytes }.Encode(2);
        }

        if (crc16)
        {
            bytes = new Crc16Encap
            {
                EncapsulatedCommandClass = (ZWaveCommandClassId)bytes[0],
                EncapsulatedCommand = bytes[1],
                Data = bytes.AsMemory(2),
                Checksum = Crc16.Compute([(byte)ZWaveCommandClassId.Crc16Encap, Crc16Encap.CommandId, .. bytes])
            }.Encode(1);
        }

        Stick.SendFrame(FrameType.Request, FunctionId.ApplicationCommandHandler, ApplicationCommand(nodeId, bytes));
    }

    // Called under the stick's lock.
    private List<byte[]>? HandleRequest(DataFrame request) => request.Function switch
    {
        FunctionId.GetNodeProtocolInfo => [Response(FunctionId.GetNodeProtocolInfo, GetProtocolInfo(request.Payload[0]))],
        FunctionId.SendData => HandleSendData(request.Payload),
        FunctionId.RequestNodeInfo => HandleRequestNodeInfo(request.Payload[0]),
        FunctionId.SendDataAbort => [],
        FunctionId.GetSerialApiInitData => [Response(FunctionId.GetSerialApiInitData, GetNodeList())],
        FunctionId.SerialApiSetup => Answer(SetupAnswer, FunctionId.SerialApiSetup, AnswerSetup(request.Payload[0])),
        FunctionId.GetPriorityRoute => Answer(PriorityRouteAnswer, FunctionId.GetPriorityRoute, GetPriorityRoute(request.Payload[0])),
        FunctionId.GetRoutingInfo => Answer(RoutingInfoAnswer, FunctionId.GetRoutingInfo, GetRoutingInfo(request.Payload[0])),
        _ => Management.Handle(request)
    };

    // Called under the stick's lock; a test that sets its own acknowledgement handler replaces this one.
    private FakeAcknowledgement? Acknowledge(DataFrame request)
    {
        var answer = request.Function switch
        {
            FunctionId.SerialApiSetup => SetupAnswer,
            FunctionId.GetPriorityRoute => PriorityRouteAnswer,
            FunctionId.GetRoutingInfo => RoutingInfoAnswer,
            _ => SimulatedAnswer.Answer
        };
        return answer == SimulatedAnswer.Refused ? FakeAcknowledgement.Nak : null;
    }

    // Called under the lock or from the constructor.
    private byte[] GetCapabilities() => [0x01, 0x01, 0x00, 0x86, 0x00, 0x01, 0x00, 0x5A, .. _functionBitmask];

    // GetSupportedCommands lists only the transmit report, and SetTxStatusReport enables it; [0x00, command] is "unsupported".
    private byte[] AnswerSetup(byte command) => TransmitReport is null ? [0x00, command] : command switch
    {
        0x01 => [0x01, 0x02],
        0x02 => [0x02, 0x01],
        _ => [0x00, command]
    };

    private static List<byte[]> Answer(SimulatedAnswer answer, byte function, byte[] payload) =>
        answer == SimulatedAnswer.Silent ? [] : [Response(function, payload)];

    private byte[] GetPriorityRoute(byte nodeId) =>
        PriorityRoutes.TryGetValue(nodeId, out var route) ? route : [nodeId, 0x01, 0x00, 0x00, 0x00, 0x00, 0x03];

    private byte[] GetRoutingInfo(byte nodeId)
    {
        if (RoutingInfoResponses.TryGetValue(nodeId, out var response))
        {
            return response;
        }

        byte[] neighbors;
        if (!Neighbors.TryGetValue(nodeId, out var configured))
        {
            lock (_lock)
            {
                neighbors = _networkNodeIds.Where(id => id != nodeId).ToArray();
            }
        }
        else
        {
            neighbors = configured;
        }

        return ToBitmask(neighbors);
    }

    private static byte[] ToBitmask(IEnumerable<byte> nodeIds)
    {
        var nodeBitmask = new byte[29];
        foreach (var nodeId in nodeIds)
        {
            nodeBitmask[(nodeId - 1) / 8] |= (byte)(1 << ((nodeId - 1) % 8));
        }

        return nodeBitmask;
    }

    private byte[] GetNodeList()
    {
        if (TryReject(ref _invalidNodeLists))
        {
            return [0x05];
        }

        byte[] nodeBitmask;
        lock (_lock)
        {
            nodeBitmask = ToBitmask(_networkNodeIds);
        }

        return [0x05, 0x08, 29, .. nodeBitmask, 0x05, 0x00];
    }

    private byte[] GetProtocolInfo(byte nodeId)
    {
        if (nodeId == OwnNodeId)
        {
            return ControllerProtocolInfo;
        }

        if (ProtocolInfoOverrides.TryGetValue(nodeId, out var protocolInfo))
        {
            return protocolInfo;
        }

        return Nodes.TryGetValue(nodeId, out var node) ? node.ProtocolInfo : UnknownNodeProtocolInfo;
    }

    private List<byte[]> HandleSendData(byte[] payload)
    {
        if (TryReject(ref _rejectedSendData))
        {
            return [Response(FunctionId.SendData, [0x00])];
        }

        // The payload is node ID, data length, data, transmit options and callback ID.
        var nodeId = payload[0];
        var callbackId = payload[^1];
        var (endpoint, command) = Unwrap(payload.AsSpan(2, payload[1]));
        var answers = new List<(byte Endpoint, IZWaveCommand Command)>();
        var status = Nodes.TryGetValue(nodeId, out var node) ? node.Receive(endpoint, command, answers) : ZWaveTransmitStatus.NoAck;

        var frames = new List<byte[]>
        {
            Response(FunctionId.SendData, [0x01]),
            FrameEncoder.Encode(FrameType.Request, FunctionId.SendData, [callbackId, (byte)status, .. TransmitReport ?? [0x00, 0x02]])
        };
        foreach (var (answerEndpoint, answer) in answers)
        {
            frames.Add(FrameEncoder.Encode(FrameType.Request, FunctionId.ApplicationCommandHandler, ApplicationCommand(nodeId, Encode(answer, answerEndpoint))));
        }

        return frames;
    }

    private bool TryReject(ref int rejected)
    {
        lock (_lock)
        {
            if (rejected == 0)
            {
                return false;
            }

            rejected--;
            return true;
        }
    }

    private List<byte[]> HandleRequestNodeInfo(byte nodeId)
    {
        if (TryReject(ref _rejectedRequestNodeInfo))
        {
            return [Response(FunctionId.RequestNodeInfo, [0x00])];
        }

        var update = Nodes.TryGetValue(nodeId, out var node) && node.IsReachable
            ? FrameEncoder.Encode(FrameType.Request, FunctionId.ApplicationUpdate, [ApplicationUpdateType.NodeInfoReceived, nodeId, .. node.NodeInformation])
            : FrameEncoder.Encode(FrameType.Request, FunctionId.ApplicationUpdate, [ApplicationUpdateType.NodeInfoRequestFailed, 0x00, 0x00]);
        return [Response(FunctionId.RequestNodeInfo, [0x01]), update];
    }

    // The host addresses an endpoint as the destination of Multi Channel or as the instance of Multi Instance.
    private static (byte Endpoint, IZWaveCommand Command) Unwrap(ReadOnlySpan<byte> data) => ZWaveCommandDecoder.Decode(data) switch
    {
        MultiChannelCmdEncap encapsulation => (encapsulation.DestinationEndPoint, Inner(encapsulation.EncapsulatedCommandClass, encapsulation.EncapsulatedCommand, encapsulation.Parameter.Span)),
        MultiChannelMultiInstanceCmdEncap encapsulation => (encapsulation.Instance, Inner(encapsulation.EncapsulatedCommandClass, encapsulation.EncapsulatedCommand, encapsulation.Parameter.Span)),
        var command => ((byte)0, command)
    };

    private static IZWaveCommand Inner(ZWaveCommandClassId commandClass, byte command, ReadOnlySpan<byte> parameter) =>
        ZWaveCommandDecoder.Decode([(byte)commandClass, command, .. parameter]);

    // A node answers from an endpoint as the source of Multi Channel.
    private static byte[] Encode(IZWaveCommand command, byte endpoint)
    {
        var inner = command.Encode(ZWaveCommandClasses.GetLatestVersion(command.CommandClass));
        return endpoint == 0 ? inner : new MultiChannelCmdEncap
        {
            SourceEndPoint = endpoint,
            DestinationEndPoint = 0,
            BitAddress = false,
            EncapsulatedCommandClass = (ZWaveCommandClassId)inner[0],
            EncapsulatedCommand = inner[1],
            Parameter = inner.AsMemory(2)
        }.Encode(MultiChannelCmdEncap.MinimumVersion);
    }

    private static byte[] ApplicationCommand(byte nodeId, byte[] command) => [0x00, nodeId, (byte)command.Length, .. command];

    private static byte[] Response(byte function, byte[] payload) => FrameEncoder.Encode(FrameType.Response, function, payload);
}
