using Namotion.Interceptor.Testing;
using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.Diagnostics;
using Namotion.ZWave.SerialApi;
using Namotion.ZWave.Tests.Testing.Simulation;

namespace Namotion.ZWave.Tests.Diagnostics;

public class LinkCountingTests
{
    private static readonly TimeSpan NotAcceptedDelay = TimeSpan.FromMilliseconds(500);
    // Not the default of 1 s, which the connect's diagnostic requests also use for their response timeout.
    private static readonly TimeSpan ReportTimeout = TimeSpan.FromSeconds(2);

    [Fact]
    public async Task WhenTheThirdAttemptIsAcknowledged_ThenOneTransmitAndTwoFailuresAreCounted()
    {
        // Arrange
        var node = SimulatedNodes.BinarySwitch(20);
        node.MissedAcknowledgements = 2;
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectWithLinkDiagnosticsAsync().WaitAsync(TestTimeouts.Default);

        // Act
        await controller.Nodes[20].Endpoints[0].SendAsync(new SwitchBinarySet { TargetValue = SwitchBinaryTargetValue.On }).WaitAsync(TestTimeouts.Default);

        // Assert
        var statistics = controller.Nodes[20].LinkStatistics!.Value;
        Assert.Equal(1, statistics.TransmitCount);
        Assert.Equal(2, statistics.TransmitFailureCount);
        Assert.Equal(0, statistics.CommandFailureCount);
        Assert.Equal(ZWaveTransmitStatus.Ok, statistics.LastTransmitStatus);
    }

    [Fact]
    public async Task WhenNoAttemptIsAcknowledged_ThenThreeFailuresAndOneCommandFailureAreCounted()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.Dead(9));
        await using var controller = await simulator.ConnectWithLinkDiagnosticsAsync().WaitAsync(TestTimeouts.Default);

        // Act
        var exception = await Record.ExceptionAsync(() => controller.Nodes[9].Endpoints[0].SendAsync(new SwitchBinaryGet()).WaitAsync(TestTimeouts.Default));

        // Assert
        Assert.IsType<ZWaveTransmitException>(exception);
        var statistics = controller.Nodes[9].LinkStatistics!.Value;
        Assert.Equal(0, statistics.TransmitCount);
        Assert.Equal(3, statistics.TransmitFailureCount);
        Assert.Equal(1, statistics.CommandFailureCount);
        Assert.Equal(ZWaveTransmitStatus.NoAck, statistics.LastTransmitStatus);
    }

    [Fact]
    public async Task WhenAPingIsNotAcknowledged_ThenOneFailureAndOneCommandFailureAreCounted()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.Dead(9));
        await using var controller = await simulator.ConnectWithLinkDiagnosticsAsync().WaitAsync(TestTimeouts.Default);

        // Act
        var alive = await controller.Nodes[9].PingAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.False(alive);
        var statistics = controller.Nodes[9].LinkStatistics!.Value;
        Assert.Equal(1, statistics.TransmitFailureCount);
        Assert.Equal(1, statistics.CommandFailureCount);
    }

    [Fact]
    public async Task WhenANodeThatCanSleepMissesTheAttemptBecauseItIsAsleep_ThenNothingIsCountedUntilTheTransmitAfterTheWakeUp()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        await using var controller = await simulator.ConnectWithLinkDiagnosticsAsync().WaitAsync(TestTimeouts.Default);
        var network = controller.Network;
        var node = controller.Nodes[21];
        // Awake by a wake-up signal rather than a transmission, which would be counted; the device itself still sleeps.
        await network.InvokeAsync(() => network.OnFrameReceived(node, isWakeUpSignal: true)).WaitAsync(TestTimeouts.Default);

        // Act
        var battery = node.Endpoints[0].GetAsync<BatteryReport>(new BatteryGet());
        await AsyncTestHelpers.WaitUntilAsync(() => node.Status == ZWaveNodeStatus.Asleep);
        var writtenWhileAsleep = CountBatteryFrames(simulator);
        var whileAsleep = node.LinkStatistics!.Value;
        simulator.WakeUp(21);
        await battery.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(1, writtenWhileAsleep);
        Assert.Equal(0, whileAsleep.TransmitCount);
        Assert.Equal(0, whileAsleep.TransmitFailureCount);
        Assert.Equal(0, whileAsleep.CommandFailureCount);
        Assert.Null(whileAsleep.LastTransmitStatus);
        var statistics = node.LinkStatistics.Value;
        Assert.Equal(1, statistics.TransmitCount);
        Assert.Equal(0, statistics.TransmitFailureCount);
        Assert.Equal(0, statistics.CommandFailureCount);
    }

    [Fact]
    public async Task WhenAPingToANodeThatIsAsleepIsNotAcknowledged_ThenNothingIsCounted()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        await using var controller = await simulator.ConnectWithLinkDiagnosticsAsync().WaitAsync(TestTimeouts.Default);
        var node = controller.Nodes[21];

        // Act
        var alive = await node.PingAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.False(alive);
        Assert.Equal(ZWaveNodeStatus.Asleep, node.Status);
        var statistics = node.LinkStatistics!.Value;
        Assert.Equal(0, statistics.TransmitFailureCount);
        Assert.Equal(0, statistics.CommandFailureCount);
        Assert.Null(statistics.LastTransmitStatus);
    }

    [Fact]
    public async Task WhenANodeThatCanSleepDoesNotAcknowledgeAfterItSentAFrame_ThenEachAttemptAndTheCommandFailureAreCounted()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        await using var controller = await simulator.ConnectWithLinkDiagnosticsAsync().WaitAsync(TestTimeouts.Default);
        var network = controller.Network;
        var node = controller.Nodes[21];
        await network.InvokeAsync(() => network.OnFrameReceived(node, isWakeUpSignal: true)).WaitAsync(TestTimeouts.Default);
        // Each SendData counts a frame from the node before its NoAck is handled: the dispatch loop runs work in order.
        var handleRequest = simulator.Stick.RequestHandler!;
        simulator.Stick.RequestHandler = request =>
        {
            if (request.Function == FunctionId.SendData)
            {
                _ = network.InvokeAsync(() => node.State = node.State with { ActivitySequence = node.State.ActivitySequence + 1 });
            }

            return handleRequest(request);
        };

        // Act
        var exception = await Record.ExceptionAsync(() => node.Endpoints[0].GetAsync<BatteryReport>(new BatteryGet()).WaitAsync(TestTimeouts.Default));

        // Assert
        Assert.Equal(ZWaveTransmitStatus.NoAck, Assert.IsType<ZWaveTransmitException>(exception).TransmitStatus);
        Assert.Equal(3, CountBatteryFrames(simulator));
        var statistics = node.LinkStatistics!.Value;
        Assert.Equal(0, statistics.TransmitCount);
        Assert.Equal(3, statistics.TransmitFailureCount);
        Assert.Equal(1, statistics.CommandFailureCount);
    }

    [Theory]
    [InlineData(0, 2, ZWaveTransmitStatus.Ok, typeof(WakeUpNoMoreInformation))]
    [InlineData(1, 1, ZWaveTransmitStatus.NoAck, typeof(BatteryGet))]
    public async Task WhenWakeUpNoMoreInformationIsSent_ThenItIsCountedByItsStatusAndNeverAsACommandFailure(
        int missedAcknowledgements, long expectedTransmits, ZWaveTransmitStatus expectedStatus, Type expectedLastReceived)
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        await using var controller = await simulator.ConnectWithLinkDiagnosticsAsync().WaitAsync(TestTimeouts.Default);
        var node = controller.Nodes[21];
        var battery = node.Endpoints[0].GetAsync<BatteryReport>(new BatteryGet());
        await AsyncTestHelpers.WaitUntilAsync(() => node.Status == ZWaveNodeStatus.Asleep);
        simulator.WakeUp(21);
        await battery.WaitAsync(TestTimeouts.Default);
        simulator.Nodes[21].MissedAcknowledgements = missedAcknowledgements;

        // Act
        await simulator.AdvanceUntilAsleepAsync(node);

        // Assert
        Assert.Equal(0, simulator.Nodes[21].MissedAcknowledgements);
        Assert.IsType(expectedLastReceived, simulator.Nodes[21].Received[^1].Command);
        var statistics = node.LinkStatistics!.Value;
        Assert.Equal(expectedTransmits, statistics.TransmitCount);
        Assert.Equal(missedAcknowledgements, statistics.TransmitFailureCount);
        Assert.Equal(0, statistics.CommandFailureCount);
        Assert.Equal(expectedStatus, statistics.LastTransmitStatus);
    }

    [Fact]
    public async Task WhenTheControllerDoesNotAcceptWakeUpNoMoreInformation_ThenNothingIsCounted()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        await using var controller = await simulator.ConnectWithLinkDiagnosticsAsync().WaitAsync(TestTimeouts.Default);
        var node = controller.Nodes[21];
        var battery = node.Endpoints[0].GetAsync<BatteryReport>(new BatteryGet());
        await AsyncTestHelpers.WaitUntilAsync(() => node.Status == ZWaveNodeStatus.Asleep);
        simulator.WakeUp(21);
        await battery.WaitAsync(TestTimeouts.Default);
        var before = node.LinkStatistics!.Value;
        simulator.RejectedSendData = 1;

        // Act
        await simulator.AdvanceUntilAsleepAsync(node);

        // Assert
        Assert.Equal(0, simulator.RejectedSendData);
        Assert.IsType<BatteryGet>(simulator.Nodes[21].Received[^1].Command);
        Assert.Equal(1, before.TransmitCount);
        Assert.Equal(WithoutReads(before), WithoutReads(node.LinkStatistics.Value));
    }

    // The route and neighbor reads of the connect may still complete after the snapshot was taken.
    private static ZWaveLinkStatistics WithoutReads(ZWaveLinkStatistics statistics) =>
        statistics with { Route = null, Neighbors = null, LastReadTime = null };

    [Fact]
    public async Task WhenTheControllerDoesNotAcceptAnAttempt_ThenTheAttemptIsNotCounted()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20)) { RejectedSendData = 1 };
        await using var controller = await simulator.ConnectWithLinkDiagnosticsAsync().WaitAsync(TestTimeouts.Default);

        // Act
        var send = controller.Nodes[20].Endpoints[0].SendAsync(new SwitchBinarySet { TargetValue = SwitchBinaryTargetValue.On });
        await simulator.Time.WaitForTimerAsync(NotAcceptedDelay);
        simulator.Time.Advance(NotAcceptedDelay);
        await send.WaitAsync(TestTimeouts.Default);

        // Assert
        var statistics = controller.Nodes[20].LinkStatistics!.Value;
        Assert.Equal(1, statistics.TransmitCount);
        Assert.Equal(0, statistics.TransmitFailureCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenAGetGetsNoReport_ThenOneResponseTimeoutIsCounted(bool returnsNullOnTimeout)
    {
        // Arrange
        var node = SimulatedNodes.BinarySwitch(20);
        node.DroppedAnswers = 1;
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectWithLinkDiagnosticsAsync(new ZWaveControllerOptions { ReportTimeout = ReportTimeout }).WaitAsync(TestTimeouts.Default);
        var endpoint = controller.Nodes[20].Endpoints[0];

        // Act
        var get = GetAsync();
        await simulator.Time.WaitForTimerAsync(ReportTimeout);
        simulator.Time.Advance(ReportTimeout);
        SwitchBinaryReport? report = null;
        var exception = await Record.ExceptionAsync(async () => report = await get.WaitAsync(TestTimeouts.Default));

        // Assert
        Assert.Null(report);
        Assert.Equal(returnsNullOnTimeout ? null : typeof(ZWaveTimeoutException), exception?.GetType());
        var statistics = controller.Nodes[20].LinkStatistics!.Value;
        Assert.Equal(1, statistics.ResponseTimeoutCount);
        Assert.Equal(1, statistics.TransmitCount);
        Assert.Equal(0, statistics.CommandFailureCount);

        async Task<SwitchBinaryReport?> GetAsync() => returnsNullOnTimeout
            ? await endpoint.GetOrNullAsync<SwitchBinaryReport>(new SwitchBinaryGet(), null, CancellationToken.None)
            : await endpoint.GetAsync<SwitchBinaryReport>(new SwitchBinaryGet());
    }

    [Fact]
    public async Task WhenAGetGetsItsReport_ThenNoResponseTimeoutIsCountedAndTheReportIsCountedAsReceived()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var controller = await simulator.ConnectWithLinkDiagnosticsAsync().WaitAsync(TestTimeouts.Default);

        // Act
        await controller.Nodes[20].Endpoints[0].GetAsync<SwitchBinaryReport>(new SwitchBinaryGet()).WaitAsync(TestTimeouts.Default);

        // Assert
        var statistics = controller.Nodes[20].LinkStatistics!.Value;
        Assert.Equal(0, statistics.ResponseTimeoutCount);
        Assert.Equal(1, statistics.ReceivedCount);
        Assert.Equal(0, statistics.ReceiveErrorCount);
    }

    [Theory]
    [InlineData(new byte[] { 0xF0, 0x01 }, UnknownCommandReason.Unknown)]
    [InlineData(new byte[] { 0x98, 0x81, 0x01 }, UnknownCommandReason.Unsupported)]
    public async Task WhenAnUnknownOrUnsupportedCommandIsReceived_ThenOneReceivedAndNoReceiveErrorAreCounted(byte[] bytes, UnknownCommandReason expectedReason)
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var controller = await simulator.ConnectWithLinkDiagnosticsAsync().WaitAsync(TestTimeouts.Default);
        var received = new TaskCompletionSource<IZWaveCommand>(TaskCreationOptions.RunContinuationsAsynchronously);
        controller.CommandReceived += (_, args) => received.TrySetResult(args.Received.Command);

        // Act
        simulator.Stick.SendFrame(FrameType.Request, FunctionId.ApplicationCommandHandler, [0x00, 20, (byte)bytes.Length, .. bytes]);
        var command = await received.Task.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(expectedReason, Assert.IsType<UnknownCommand>(command).Reason);
        var statistics = controller.Nodes[20].LinkStatistics!.Value;
        Assert.Equal(1, statistics.ReceivedCount);
        Assert.Equal(0, statistics.ReceiveErrorCount);
    }

    [Fact]
    public async Task WhenACrc16FrameHasAWrongChecksum_ThenOneReceivedAndOneReceiveErrorAreCounted()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var controller = await simulator.ConnectWithLinkDiagnosticsAsync().WaitAsync(TestTimeouts.Default);
        var received = new TaskCompletionSource<IZWaveCommand>(TaskCreationOptions.RunContinuationsAsynchronously);
        controller.CommandReceived += (_, args) => received.TrySetResult(args.Received.Command);
        byte[] encapsulated = [(byte)ZWaveCommandClassId.Crc16Encap, Crc16Encap.CommandId, (byte)ZWaveCommandClassId.SwitchBinary, SwitchBinaryReport.CommandId, 0xFF];
        var wrongChecksum = (ushort)(Crc16.Compute(encapsulated) ^ 0xFFFF);

        // Act
        simulator.Stick.SendFrame(FrameType.Request, FunctionId.ApplicationCommandHandler,
            [0x00, 20, (byte)(encapsulated.Length + 2), .. encapsulated, (byte)(wrongChecksum >> 8), (byte)wrongChecksum]);
        var command = await received.Task.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(UnknownCommandReason.Malformed, Assert.IsType<UnknownCommand>(command).Reason);
        var statistics = controller.Nodes[20].LinkStatistics!.Value;
        Assert.Equal(1, statistics.ReceivedCount);
        Assert.Equal(1, statistics.ReceiveErrorCount);
    }

    [Fact]
    public async Task WhenASupervisionAnswerNeedsTwoAttempts_ThenOneTransmitAndOneFailureAreCounted()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var controller = await simulator.ConnectWithLinkDiagnosticsAsync().WaitAsync(TestTimeouts.Default);
        simulator.Nodes[20].MissedAcknowledgements = 1;
        var node = controller.Nodes[20];

        // Act
        simulator.SendCommand(20, new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.On }, supervisionSessionId: 5);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => node.LinkStatistics is { TransmitCount: 1, TransmitFailureCount: 1 });
        var statistics = node.LinkStatistics!.Value;
        Assert.Equal(1, statistics.ReceivedCount);
        Assert.Equal(0, statistics.CommandFailureCount);
    }

    [Theory]
    // An always listening switch.
    [InlineData(false, false, 3, null)]
    // A sleeping sensor that is marked asleep.
    [InlineData(true, false, 0, ZWaveNodeStatus.Asleep)]
    // A sleeping sensor that woke up.
    [InlineData(true, true, 3, ZWaveNodeStatus.Awake)]
    public async Task WhenASupervisionAnswerFailsAllAttempts_ThenOnlyANodeNotMarkedAsleepGetsTransmitFailures(
        bool canSleep, bool isWokenUp, long expectedFailures, ZWaveNodeStatus? expectedStatus)
    {
        // Arrange
        byte nodeId = canSleep ? (byte)21 : (byte)20;
        var logger = new RecordingLogger();
        var simulator = new SimulatedController(canSleep ? SimulatedNodes.SleepingSensor(nodeId) : SimulatedNodes.BinarySwitch(nodeId));
        await using var controller = await simulator.ConnectWithLinkDiagnosticsAsync(loggerFactory: new RecordingLoggerFactory(logger)).WaitAsync(TestTimeouts.Default);
        var network = controller.Network;
        var node = controller.Nodes[nodeId];
        if (isWokenUp)
        {
            await network.InvokeAsync(() => network.OnFrameReceived(node, isWakeUpSignal: true)).WaitAsync(TestTimeouts.Default);
        }

        simulator.Nodes[nodeId].MissedAcknowledgements = 3;
        IZWaveCommand command = canSleep
            ? new BatteryReport { BatteryLevel = 80 }
            : new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.On };

        // Act
        simulator.SendCommand(nodeId, command, supervisionSessionId: 5);

        // Assert
        // The failure is logged after the last attempt was posted to the dispatch loop, so every attempt is applied once a
        // work item queued afterwards ran.
        await AsyncTestHelpers.WaitUntilAsync(() => logger.Entries.Any(entry => entry.Message.Contains("Supervision Report of session 5", StringComparison.Ordinal)));
        await network.InvokeAsync(static () => { }).WaitAsync(TestTimeouts.Default);
        // Unlike a command, a Supervision answer has no wake-up sequence to judge by, so only a node marked asleep is skipped.
        if (expectedStatus is { } status)
        {
            Assert.Equal(status, node.Status);
        }

        Assert.Equal(3, simulator.Stick.ReceivedDataFrames.Count(frame => frame.Function == FunctionId.SendData));
        var statistics = node.LinkStatistics!.Value;
        Assert.Equal(1, statistics.ReceivedCount);
        Assert.Equal(expectedFailures, statistics.TransmitFailureCount);
        Assert.Equal(0, statistics.TransmitCount);
        Assert.Equal(0, statistics.CommandFailureCount);
        Assert.Equal(expectedFailures == 0 ? null : ZWaveTransmitStatus.NoAck, statistics.LastTransmitStatus);
    }

    [Fact]
    public async Task WhenTheOptionIsOff_ThenNothingIsCountedOrReadAndOnlyTheCommandIsSent()
    {
        // Arrange
        var node = SimulatedNodes.BinarySwitch(20);
        node.MissedAcknowledgements = 1;
        var simulator = new SimulatedController(node) { TransmitReport = SimulatedController.CreateTransmitReport(0xB9) };
        // With network management stopped, a connect with the option on would enable the transmit report.
        await using var controller = await simulator.ConnectAsync(new ZWaveControllerOptions { StopNetworkManagementOnConnect = true }).WaitAsync(TestTimeouts.Default);

        // Act
        await controller.Nodes[20].Endpoints[0].GetAsync<SwitchBinaryReport>(new SwitchBinaryGet()).WaitAsync(TestTimeouts.Default);
        var exception = Record.Exception(() => { _ = controller.Nodes[20].ReadLinkDiagnosticsAsync(); });

        // Assert
        Assert.IsType<InvalidOperationException>(exception);
        Assert.Null(controller.Nodes[20].LinkStatistics);
        Assert.Null(controller.Nodes[20].Link);
        Assert.DoesNotContain(simulator.Stick.ReceivedDataFrames,
            frame => frame.Function is FunctionId.SerialApiSetup or FunctionId.GetRoutingInfo or FunctionId.GetPriorityRoute);
        Assert.Equal(2, simulator.Stick.ReceivedDataFrames.Count(frame => frame.Function == FunctionId.SendData));
    }

    private static int CountBatteryFrames(SimulatedController simulator) =>
        simulator.Stick.ReceivedDataFrames.Count(frame => frame.Function == FunctionId.SendData && frame.Payload[2] == (byte)ZWaveCommandClassId.Battery);
}
