using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Testing;
using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.Network;
using Namotion.ZWave.SerialApi;
using Namotion.ZWave.Tests.Testing.Simulation;

namespace Namotion.ZWave.Tests.Network;

public class ReceivingTests
{
    private static readonly TimeSpan ReportTimeout = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan NotAcceptedDelay = TimeSpan.FromMilliseconds(500);

    [Fact]
    public async Task WhenANodeSendsAReport_ThenTheNodeAndTheControllerRaiseCommandReceivedInOrder()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var events = new ConcurrentQueue<string>();
        controller.Nodes[20].CommandReceived += (_, args) => events.Enqueue($"node {args.Received.Command.GetType().Name}");
        controller.CommandReceived += (_, args) => events.Enqueue($"controller {args.Node.Id} {args.Received.Endpoint}");

        // Act
        simulator.SendCommand(20, new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.On });
        await AsyncTestHelpers.WaitUntilAsync(() => events.Count == 2);

        // Assert
        Assert.Equal(new[] { "node SwitchBinaryReport", "controller 20 0" }, events);
    }

    [Fact]
    public async Task WhenAGetIsAnswered_ThenGetAsyncReturnsTheReportAndCommandReceivedIsRaisedToo()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var raised = 0;
        controller.CommandReceived += (_, _) => Interlocked.Increment(ref raised);

        // Act
        var report = await controller.Nodes[20].Endpoints[0].GetAsync<SwitchBinaryReport>(new SwitchBinaryGet()).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.False(report.IsOn);
        await AsyncTestHelpers.WaitUntilAsync(() => Volatile.Read(ref raised) == 1);
    }

    [Fact]
    public async Task WhenAGetIsSentToAMultiChannelEndpoint_ThenGetAsyncReturnsTheReportOfThatEndpoint()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.MultiChannelSwitch(30));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var node = controller.Nodes[30];
        var endpoint = new ZWaveEndpoint(node, 2);
        await controller.Network.InvokeAsync(() =>
            {
                node.Endpoints[0].State = EndpointState.Create(
                    [new(ZWaveCommandClassId.MultiChannel, new CommandClassState(4, IsSupported: true, IsControlled: false, IsInterviewed: false))]);
                node.State = node.State with { Endpoints = [node.Endpoints[0], endpoint] };
            })
            .WaitAsync(TestTimeouts.Default);
        ZWaveReceivedCommand? raised = null;
        node.CommandReceived += (_, args) => raised = args.Received;

        // Act
        var report = await endpoint.GetAsync<SwitchBinaryReport>(new SwitchBinaryGet()).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.False(report.IsOn);
        Assert.Equal((byte)2, Assert.Single(simulator.Nodes[30].Received).Endpoint);
        await AsyncTestHelpers.WaitUntilAsync(() => raised is not null);
        Assert.Equal((byte)2, raised!.Endpoint);
        Assert.Equal(ZWaveEncapsulationLayers.MultiChannel, raised.Encapsulation);
    }

    [Fact]
    public async Task WhenTheNodeDoesNotReport_ThenGetAsyncTimesOutAfterOneSecond()
    {
        // Arrange
        var node = SimulatedNodes.BinarySwitch(20);
        node.DroppedAnswers = 1;
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act
        var get = controller.Nodes[20].Endpoints[0].GetAsync<SwitchBinaryReport>(new SwitchBinaryGet());
        await simulator.Time.WaitForTimerAsync(ReportTimeout);
        simulator.Time.Advance(ReportTimeout);
        var exception = await Record.ExceptionAsync(() => get.WaitAsync(TestTimeouts.Default));

        // Assert
        Assert.Equal("Node 20 endpoint 0 did not answer SwitchBinaryGet with SwitchBinaryReport within 1 s.", Assert.IsType<ZWaveTimeoutException>(exception).Message);
    }

    [Fact]
    public async Task WhenTheReportTimeoutFiresRightAfterTheReportArrived_ThenGetAsyncReturnsTheReport()
    {
        // Arrange
        var node = SimulatedNodes.BinarySwitch(20);
        node.DroppedAnswers = 1;
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        // Raised after the report completed the Get's waiter, so the timeout fires before or after the Get observed it.
        controller.CommandReceived += (_, _) => simulator.Time.Advance(ReportTimeout);
        var get = controller.Nodes[20].Endpoints[0].GetAsync<SwitchBinaryReport>(new SwitchBinaryGet());
        await simulator.Time.WaitForTimerAsync(ReportTimeout);

        // Act
        simulator.SendCommand(20, new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.On });
        var report = await get.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(SwitchBinaryCurrentValue.On, report.CurrentValue);
    }

    [Fact]
    public async Task WhenGetAsyncWaitsForAReport_ThenTheNodesNextRequestIsWrittenOnlyAfterTheTimeout()
    {
        // Arrange
        var node = SimulatedNodes.BinarySwitch(20);
        node.DroppedAnswers = 1;
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var endpoint = controller.Nodes[20].Endpoints[0];
        var get = endpoint.GetAsync<SwitchBinaryReport>(new SwitchBinaryGet());
        await simulator.Time.WaitForTimerAsync(ReportTimeout);

        // Act
        var send = endpoint.SendAsync(new SwitchBinarySet { TargetValue = SwitchBinaryTargetValue.On });
        var receivedBeforeTimeout = simulator.Nodes[20].Received.Count;
        simulator.Time.Advance(ReportTimeout);
        await Record.ExceptionAsync(() => get.WaitAsync(TestTimeouts.Default));
        await send.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(1, receivedBeforeTimeout);
        Assert.Equal(2, simulator.Nodes[20].Received.Count);
    }

    [Fact]
    public async Task WhenAMatchingReportArrivesWhileTheControllerDidNotAcceptTheGet_ThenItDoesNotAnswerTheGet()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20)) { RejectedSendData = 1 };
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var unsolicitedReceived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        controller.CommandReceived += (_, args) =>
        {
            if (args.Received.Command is SwitchBinaryReport { CurrentValue: SwitchBinaryCurrentValue.On })
            {
                unsolicitedReceived.TrySetResult();
            }
        };
        var get = controller.Nodes[20].Endpoints[0].GetAsync<SwitchBinaryReport>(new SwitchBinaryGet());
        await simulator.Time.WaitForTimerAsync(NotAcceptedDelay);

        // Act
        simulator.SendCommand(20, new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.On });
        await unsolicitedReceived.Task.WaitAsync(TestTimeouts.Default);
        simulator.Time.Advance(NotAcceptedDelay);
        var report = await get.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(SwitchBinaryCurrentValue.Off, report.CurrentValue);
    }

    [Fact]
    public async Task WhenTheReportArrivesBeforeTheTransmitReport_ThenGetAsyncStillReturnsIt()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var simulatorHandler = simulator.Stick.RequestHandler!;
        var transmitReport = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var reportRaised = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        controller.CommandReceived += (_, _) => reportRaised.TrySetResult();

        // The simulator writes the response, the transmit report and the answer; the transmit report is held back here.
        simulator.Stick.RequestHandler = request =>
        {
            var frames = simulatorHandler(request);
            if (request.Function != FunctionId.SendData || frames is not { Count: > 2 })
            {
                return frames;
            }

            transmitReport.TrySetResult(frames[1]);
            return [frames[0], .. frames.Skip(2)];
        };

        // Act
        var get = controller.Nodes[20].Endpoints[0].GetAsync<SwitchBinaryReport>(new SwitchBinaryGet());
        await reportRaised.Task.WaitAsync(TestTimeouts.Default);
        simulator.Stick.SendToHost(await transmitReport.Task.WaitAsync(TestTimeouts.Default));
        var report = await get.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.False(report.IsOn);
    }

    [Fact]
    public async Task WhenAReportDoesNotMatchThePredicate_ThenGetAsyncWaitsForTheMatchingOne()
    {
        // Arrange
        var node = SimulatedNodes.SleepingSensor(21);
        node.On<SensorMultilevelGet>(get => new SensorMultilevelReport { SensorType = get.SensorType ?? SensorMultilevelSensorType.Temperature, Scale = 0, Precision = 0, SensorValue = new byte[] { 0x2A } });
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var endpoint = controller.Nodes[21].Endpoints[0];
        // The sensor type of the Get exists from version 5; without it the node would report its default sensor.
        await controller.Network.InvokeAsync(() =>
                endpoint.State = EndpointState.Create([new(ZWaveCommandClassId.SensorMultilevel, new CommandClassState(5, IsSupported: true, IsControlled: false, IsInterviewed: false))]))
            .WaitAsync(TestTimeouts.Default);
        simulator.WakeUp(21);

        // Act
        var get = endpoint.GetAsync<SensorMultilevelReport>(
            new SensorMultilevelGet { SensorType = SensorMultilevelSensorType.RelativeHumidity, Scale = 0 },
            report => report.SensorType == SensorMultilevelSensorType.RelativeHumidity);
        simulator.SendCommand(21, new SensorMultilevelReport { SensorType = SensorMultilevelSensorType.Temperature, Scale = 0, Precision = 0, SensorValue = new byte[] { 0x15 } });
        var report = await get.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(SensorMultilevelSensorType.RelativeHumidity, report.SensorType);
    }

    [Fact]
    public async Task WhenThePredicateThrows_ThenGetAsyncFailsWithItsExceptionAndTheReportIsStillRaised()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var raised = 0;
        controller.CommandReceived += (_, _) => Interlocked.Increment(ref raised);

        // Act
        var exception = await Record.ExceptionAsync(() => controller.Nodes[20].Endpoints[0]
            .GetAsync<SwitchBinaryReport>(new SwitchBinaryGet(), _ => throw new InvalidOperationException("The predicate failed."))
            .WaitAsync(TestTimeouts.Default));

        // Assert
        Assert.Equal("The predicate failed.", Assert.IsType<InvalidOperationException>(exception).Message);
        await AsyncTestHelpers.WaitUntilAsync(() => Volatile.Read(ref raised) == 1);
    }

    [Fact]
    public async Task WhenThePredicateThrowsOnAReportThatPrecedesTheNodesNoAck_ThenGetAsyncFailsWithThePredicatesException()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var handler = simulator.Stick.RequestHandler!;
        // The report arrives before the transmit report, which says that the node acknowledged none of the attempts.
        simulator.Stick.RequestHandler = request => request.Function == FunctionId.SendData && request.Payload[2] == (byte)ZWaveCommandClassId.SwitchBinary
            ?
            [
                FrameEncoder.Encode(FrameType.Response, FunctionId.SendData, [0x01]),
                FrameEncoder.Encode(FrameType.Request, FunctionId.ApplicationCommandHandler, [0x00, 20, 0x03, (byte)ZWaveCommandClassId.SwitchBinary, SwitchBinaryReport.CommandId, 0xFF]),
                FrameEncoder.Encode(FrameType.Request, FunctionId.SendData, [request.Payload[^1], (byte)ZWaveTransmitStatus.NoAck, 0x00, 0x02])
            ]
            : handler(request);
        await using var controller = await simulator.ConnectAsync(new ZWaveControllerOptions { SendDataAttempts = 1 }).WaitAsync(TestTimeouts.Default);

        // Act
        var exception = await Record.ExceptionAsync(() => controller.Nodes[20].Endpoints[0]
            .GetAsync<SwitchBinaryReport>(new SwitchBinaryGet(), _ => throw new InvalidOperationException("The predicate failed."))
            .WaitAsync(TestTimeouts.Default));

        // Assert
        Assert.Equal("The predicate failed.", Assert.IsType<InvalidOperationException>(exception).Message);
    }

    [Fact]
    public async Task WhenThePredicateThrowsOnAReportThatPrecedesAFailedTransmission_ThenGetAsyncFailsWithThePredicatesException()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var handler = simulator.Stick.RequestHandler!;
        // The report arrives before the transmit report of the only attempt, which says that the controller found no route.
        simulator.Stick.RequestHandler = request => request.Function == FunctionId.SendData && request.Payload[2] == (byte)ZWaveCommandClassId.SwitchBinary
            ?
            [
                FrameEncoder.Encode(FrameType.Response, FunctionId.SendData, [0x01]),
                FrameEncoder.Encode(FrameType.Request, FunctionId.ApplicationCommandHandler, [0x00, 20, 0x03, (byte)ZWaveCommandClassId.SwitchBinary, SwitchBinaryReport.CommandId, 0xFF]),
                FrameEncoder.Encode(FrameType.Request, FunctionId.SendData, [request.Payload[^1], (byte)ZWaveTransmitStatus.NoRoute, 0x00, 0x02])
            ]
            : handler(request);
        await using var controller = await simulator.ConnectAsync(new ZWaveControllerOptions { SendDataAttempts = 1 }).WaitAsync(TestTimeouts.Default);

        // Act
        var exception = await Record.ExceptionAsync(() => controller.Nodes[20].Endpoints[0]
            .GetAsync<SwitchBinaryReport>(new SwitchBinaryGet(), _ => throw new InvalidOperationException("The predicate failed."))
            .WaitAsync(TestTimeouts.Default));

        // Assert
        Assert.Equal("The predicate failed.", Assert.IsType<InvalidOperationException>(exception).Message);
    }

    [Fact]
    public async Task WhenGetAsyncIsCanceledWhileWaitingForTheReport_ThenItIsCanceledAndTheNextRequestIsWritten()
    {
        // Arrange
        var node = SimulatedNodes.BinarySwitch(20);
        node.DroppedAnswers = 1;
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var endpoint = controller.Nodes[20].Endpoints[0];
        using var cancellation = new CancellationTokenSource();
        var get = endpoint.GetAsync<SwitchBinaryReport>(new SwitchBinaryGet(), cancellationToken: cancellation.Token);
        await simulator.Time.WaitForTimerAsync(ReportTimeout);

        // Act
        await cancellation.CancelAsync();
        var exception = await Record.ExceptionAsync(() => get.WaitAsync(TestTimeouts.Default));
        await endpoint.SendAsync(new SwitchBinarySet { TargetValue = SwitchBinaryTargetValue.On }).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.IsAssignableFrom<OperationCanceledException>(exception);
        Assert.Equal(2, simulator.Nodes[20].Received.Count);
    }

    [Fact]
    public async Task WhenTheControllerIsDisposedWhileGetAsyncWaitsForTheReport_ThenGetAsyncFailsAndDisposalReturns()
    {
        // Arrange
        var node = SimulatedNodes.BinarySwitch(20);
        node.DroppedAnswers = 1;
        var simulator = new SimulatedController(node);
        var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var get = controller.Nodes[20].Endpoints[0].GetAsync<SwitchBinaryReport>(new SwitchBinaryGet());
        await simulator.Time.WaitForTimerAsync(ReportTimeout);

        // Act
        await controller.DisposeAsync().AsTask().WaitAsync(TestTimeouts.Default);
        var exception = await Record.ExceptionAsync(() => get.WaitAsync(TestTimeouts.Default));

        // Assert
        Assert.IsType<ObjectDisposedException>(exception);
    }

    [Fact]
    public async Task WhenAGetMayReturnNullAndTheNodeDoesNotReport_ThenItReturnsNull()
    {
        // Arrange
        var node = SimulatedNodes.BinarySwitch(20);
        node.DroppedAnswers = 1;
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var endpoint = controller.Nodes[20].Endpoints[0];

        // Act
        var get = endpoint.Node.SendQueue.GetAsync<SwitchBinaryReport>(endpoint, new SwitchBinaryGet(), null, returnsNullOnTimeout: true, CancellationToken.None);
        await simulator.Time.WaitForTimerAsync(ReportTimeout);
        simulator.Time.Advance(ReportTimeout);
        var report = await get.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Null(report);
    }

    [Fact]
    public async Task WhenADeadNodeSendsAFrame_ThenItIsAlive()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.Dead(9));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        await controller.Nodes[9].PingAsync().WaitAsync(TestTimeouts.Default);

        // Act
        simulator.SendCommand(9, new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.Off });

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[9].Status == ZWaveNodeStatus.Alive);
    }

    [Fact]
    public async Task WhenAnAsleepNodeSendsAGet_ThenItIsAwake()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act
        simulator.SendCommand(21, new VersionGet());

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[21].Status == ZWaveNodeStatus.Awake);
    }

    [Fact]
    public async Task WhenAnAsleepNodeSendsAReport_ThenItStaysAsleep()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var raised = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        controller.CommandReceived += (_, _) => raised.TrySetResult();

        // Act
        simulator.SendCommand(21, new BatteryReport { BatteryLevel = 50 });
        await raised.Task.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(ZWaveNodeStatus.Asleep, controller.Nodes[21].Status);
    }

    [Fact]
    public async Task WhenAnUnknownCommandArrivesRepeatedly_ThenOneWarningIsLoggedPerMinuteAndTheCommandIsRaised()
    {
        // Arrange
        var logger = new RecordingLogger();
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var controller = await simulator.ConnectAsync(loggerFactory: new RecordingLoggerFactory(logger)).WaitAsync(TestTimeouts.Default);
        var raised = new ConcurrentQueue<IZWaveCommand>();
        controller.CommandReceived += (_, args) => raised.Enqueue(args.Received.Command);

        // Act
        simulator.Stick.SendFrame(FrameType.Request, FunctionId.ApplicationCommandHandler, 0x00, 20, 0x02, 0xF0, 0x01);
        simulator.Stick.SendFrame(FrameType.Request, FunctionId.ApplicationCommandHandler, 0x00, 20, 0x02, 0xF0, 0x01);
        await AsyncTestHelpers.WaitUntilAsync(() => logger.Entries.Count(entry => entry.Message.StartsWith("Node 20 sent an unknown command", StringComparison.Ordinal)) == 2);

        // Assert
        var warning = Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Warning && entry.Message.StartsWith("Node 20 sent an unknown command", StringComparison.Ordinal));
        Assert.Equal("Node 20 sent an unknown command 0xF0 0x01 (Unknown) from endpoint 0.", warning.Message);
        await AsyncTestHelpers.WaitUntilAsync(() => raised.Count == 2);
        Assert.All(raised, command => Assert.Equal(UnknownCommandReason.Unknown, Assert.IsType<UnknownCommand>(command).Reason));
    }

    [Fact]
    public async Task WhenAMalformedCommandArrives_ThenItIsLoggedAndRaised()
    {
        // Arrange
        var logger = new RecordingLogger();
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var controller = await simulator.ConnectAsync(loggerFactory: new RecordingLoggerFactory(logger)).WaitAsync(TestTimeouts.Default);
        var raised = new TaskCompletionSource<IZWaveCommand>(TaskCreationOptions.RunContinuationsAsynchronously);
        controller.CommandReceived += (_, args) => raised.TrySetResult(args.Received.Command);

        // Act
        simulator.Stick.SendFrame(FrameType.Request, FunctionId.ApplicationCommandHandler, 0x00, 20, 0x01, (byte)ZWaveCommandClassId.SwitchBinary);
        var command = await raised.Task.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(UnknownCommandReason.Malformed, Assert.IsType<UnknownCommand>(command).Reason);
        Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Warning && entry.Message.StartsWith("Node 20 sent an unknown command 0x25 0x00 (Malformed)", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenANodeOutsideTheNetworkSendsCommands_ThenOneWarningIsLoggedPerMinuteAndNoReportIsRaised()
    {
        // Arrange
        var logger = new RecordingLogger();
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var controller = await simulator.ConnectAsync(loggerFactory: new RecordingLoggerFactory(logger)).WaitAsync(TestTimeouts.Default);
        var raised = 0;
        controller.CommandReceived += (_, _) => Interlocked.Increment(ref raised);

        // Act
        simulator.SendCommand(40, new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.On });
        simulator.SendCommand(41, new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.On });
        await AsyncTestHelpers.WaitUntilAsync(() => logger.Entries.Count(entry => entry.Message.EndsWith("which is not in the network.", StringComparison.Ordinal)) == 2);

        // Assert
        Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Warning && entry.Message.EndsWith("which is not in the network.", StringComparison.Ordinal));
        Assert.Equal(0, Volatile.Read(ref raised));
    }

    [Fact]
    public async Task WhenANodeSendsACommandBeforeTheNodesAreInitialized_ThenItIsLoggedAtDebugOnly()
    {
        // Arrange
        var logger = new RecordingLogger();
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var handleRequest = simulator.Stick.RequestHandler!;
        var command = new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.On }.Encode(1);
        // Before the answer to the protocol info of node 20, so that the dispatch loop handles it before it knows the nodes.
        simulator.Stick.RequestHandler = request => request.Function == FunctionId.GetNodeProtocolInfo && request.Payload[0] == 20
            ? [FrameEncoder.Encode(FrameType.Request, FunctionId.ApplicationCommandHandler, [0x00, 20, (byte)command.Length, .. command]), .. handleRequest(request)!]
            : handleRequest(request);

        // Act
        await using var controller = await simulator.ConnectAsync(loggerFactory: new RecordingLoggerFactory(logger)).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Debug && entry.Message.EndsWith("which is not in the network.", StringComparison.Ordinal));
        Assert.DoesNotContain(logger.Entries, entry => entry.Level == LogLevel.Warning && entry.Message.EndsWith("which is not in the network.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenANodeInformationFrameArrives_ThenItsCommandClassesAreAddedToTheRootEndpoint()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act
        simulator.Stick.SendFrame(FrameType.Request, FunctionId.ApplicationUpdate, [ApplicationUpdateType.NodeInfoReceived, 20, .. simulator.Nodes[20].NodeInformation]);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].Endpoints[0].Supports(ZWaveCommandClassId.SwitchBinary));
        Assert.Equal(0, controller.Nodes[20].Endpoints[0].SupportedCommandClasses[ZWaveCommandClassId.SwitchBinary]);
        Assert.Equal(ZWaveNodeStatus.Alive, controller.Nodes[20].Status);
    }

    [Fact]
    public async Task WhenANodeInformationFrameArrivesAgain_ThenKnownVersionsAreKeptAndNoCommandClassIsRemoved()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var root = controller.Nodes[20].Endpoints[0];
        await controller.Network.InvokeAsync(() => root.State = EndpointState.Create(
            [
                new(ZWaveCommandClassId.SwitchBinary, new CommandClassState(1, IsSupported: true, IsControlled: false, IsInterviewed: true)),
                new(ZWaveCommandClassId.Association, new CommandClassState(2, IsSupported: true, IsControlled: false, IsInterviewed: false))
            ]))
            .WaitAsync(TestTimeouts.Default);

        // Act
        simulator.Stick.SendFrame(FrameType.Request, FunctionId.ApplicationUpdate, [ApplicationUpdateType.NodeInfoReceived, 20, .. simulator.Nodes[20].NodeInformation]);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => root.Supports(ZWaveCommandClassId.Version));
        Assert.Equal(1, root.SupportedCommandClasses[ZWaveCommandClassId.SwitchBinary]);
        Assert.True(root.State.CommandClasses[ZWaveCommandClassId.SwitchBinary].IsInterviewed);
        Assert.Equal(2, root.SupportedCommandClasses[ZWaveCommandClassId.Association]);
        Assert.Equal(0, root.SupportedCommandClasses[ZWaveCommandClassId.Version]);
    }

    [Fact]
    public async Task WhenAnAsleepNodeSendsItsNodeInformation_ThenItIsAwake()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act
        simulator.Stick.SendFrame(FrameType.Request, FunctionId.ApplicationUpdate, [ApplicationUpdateType.NodeInfoReceived, 21, .. simulator.Nodes[21].NodeInformation]);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[21].Status == ZWaveNodeStatus.Awake);
        Assert.True(controller.Nodes[21].Endpoints[0].Supports(ZWaveCommandClassId.WakeUp));
    }
}
