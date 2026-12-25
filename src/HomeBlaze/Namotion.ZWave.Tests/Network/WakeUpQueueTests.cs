using Namotion.Interceptor.Testing;
using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.SerialApi;
using Namotion.ZWave.Tests.Testing.Simulation;

namespace Namotion.ZWave.Tests.Network;

public class WakeUpQueueTests
{
    private static readonly TimeSpan SendToSleepDelay = TimeSpan.FromMilliseconds(250);

    [Fact]
    public async Task WhenARequestIsSentToAnAsleepNode_ThenItWaitsAndIsWrittenAfterTheWakeUpInOrder()
    {
        // Arrange
        var logger = new RecordingLogger();
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        await using var controller = await simulator.ConnectAsync(loggerFactory: new RecordingLoggerFactory(logger)).WaitAsync(TestTimeouts.Default);
        var endpoint = controller.Nodes[21].Endpoints[0];

        // Act
        var battery = endpoint.GetAsync<BatteryReport>(new BatteryGet());
        var interval = endpoint.GetAsync<WakeUpIntervalReport>(new WakeUpIntervalGet());
        await WaitUntilARequestWaitsForTheWakeUpAsync(logger);
        var writtenWhileAsleep = simulator.Stick.ReceivedDataFrames.Count(frame => frame.Function == FunctionId.SendData);
        simulator.WakeUp(21);
        var batteryReport = await battery.WaitAsync(TestTimeouts.Default);
        await interval.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(0, writtenWhileAsleep);
        Assert.Equal(87, batteryReport.BatteryLevel);
        Assert.Equal(new[] { typeof(BatteryGet), typeof(WakeUpIntervalGet) }, simulator.Nodes[21].Received.Take(2).Select(item => item.Command.GetType()));
    }

    [Fact]
    public async Task WhenTheQueueIsEmptyAfterTheWakeUp_ThenWakeUpNoMoreInformationIsSentAfter250MillisecondsAndTheNodeIsAsleep()
    {
        // Arrange
        var logger = new RecordingLogger();
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        await using var controller = await simulator.ConnectAsync(loggerFactory: new RecordingLoggerFactory(logger)).WaitAsync(TestTimeouts.Default);
        var battery = controller.Nodes[21].Endpoints[0].GetAsync<BatteryReport>(new BatteryGet());
        await WaitUntilARequestWaitsForTheWakeUpAsync(logger);

        // Act
        simulator.WakeUp(21);
        await battery.WaitAsync(TestTimeouts.Default);
        await simulator.Time.WaitForTimerAsync(SendToSleepDelay);
        var receivedBeforeDelay = simulator.Nodes[21].Received.Count;
        simulator.Time.Advance(SendToSleepDelay);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[21].Status == ZWaveNodeStatus.Asleep);

        // Assert
        Assert.Equal(1, receivedBeforeDelay);
        Assert.IsType<WakeUpNoMoreInformation>(simulator.Nodes[21].Received[^1].Command);
        Assert.False(simulator.Nodes[21].IsAwake);
    }

    [Fact]
    public async Task WhenARequestArrivesWithinTheSendToSleepDelay_ThenItIsWrittenAndTheDelayStartsAgain()
    {
        // Arrange
        var logger = new RecordingLogger();
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        await using var controller = await simulator.ConnectAsync(loggerFactory: new RecordingLoggerFactory(logger)).WaitAsync(TestTimeouts.Default);
        var endpoint = controller.Nodes[21].Endpoints[0];
        await WakeUpAndWaitForTheDelayAsync(simulator, endpoint, logger);

        // Act
        simulator.Time.Advance(SendToSleepDelay - TimeSpan.FromMilliseconds(1));
        await endpoint.GetAsync<BatteryReport>(new BatteryGet()).WaitAsync(TestTimeouts.Default);
        await simulator.Time.WaitForTimerAsync(SendToSleepDelay, occurrence: 2);
        simulator.Time.Advance(TimeSpan.FromMilliseconds(1));
        await controller.Network.InvokeAsync(() => { }).WaitAsync(TestTimeouts.Default);
        var statusBeforeSecondDelay = controller.Nodes[21].Status;
        simulator.Time.Advance(SendToSleepDelay);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[21].Status == ZWaveNodeStatus.Asleep);

        // Assert
        Assert.Equal(ZWaveNodeStatus.Awake, statusBeforeSecondDelay);
        Assert.Equal(new[] { typeof(WakeUpIntervalGet), typeof(BatteryGet), typeof(WakeUpNoMoreInformation) }, simulator.Nodes[21].Received.Select(item => item.Command.GetType()));
    }

    [Fact]
    public async Task WhenANodeThatCanSleepDoesNotAcknowledge_ThenItIsAsleepAndTheRequestIsWrittenAgainAfterTheWakeUp()
    {
        // Arrange
        var node = SimulatedNodes.SleepingSensor(21);
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        await controller.Network.InvokeAsync(() => controller.Network.OnTransmitted(controller.Nodes[21], new SendDataResult(true, ZWaveTransmitStatus.Ok))).WaitAsync(TestTimeouts.Default);

        // Act
        var battery = controller.Nodes[21].Endpoints[0].GetAsync<BatteryReport>(new BatteryGet());
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[21].Status == ZWaveNodeStatus.Asleep);
        var writtenWhileAsleep = CountBatteryFrames(simulator);
        simulator.WakeUp(21);
        var report = await battery.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(87, report.BatteryLevel);
        Assert.Equal(1, writtenWhileAsleep);
        Assert.Equal(2, CountBatteryFrames(simulator));
    }

    [Fact]
    public async Task WhenANodeThatCanSleepDoesNotAcknowledgeAfterItSentAFrame_ThenTheAttemptIsCountedAndTheRequestFailsAfterTheLastOne()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var network = controller.Network;
        var node = controller.Nodes[21];
        await network.InvokeAsync(() => network.OnTransmitted(node, new SendDataResult(true, ZWaveTransmitStatus.Ok))).WaitAsync(TestTimeouts.Default);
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
        Assert.Equal(ZWaveNodeStatus.Awake, node.Status);
    }

    [Fact]
    public async Task WhenAWakeUpNotificationArrivesBetweenAnAttemptAndItsNoAck_ThenTheAttemptIsNotCounted()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        var handler = simulator.Stick.RequestHandler!;
        var firstSendData = 0;
        // The first SendData gets its response only; the test sends its callback.
        simulator.Stick.RequestHandler = request => request.Function == FunctionId.SendData && Interlocked.Exchange(ref firstSendData, 1) == 0
            ? [FrameEncoder.Encode(FrameType.Response, FunctionId.SendData, [0x01])]
            : handler(request);
        await using var controller = await simulator.ConnectAsync(new ZWaveControllerOptions { SendDataAttempts = 1 }).WaitAsync(TestTimeouts.Default);
        var node = controller.Nodes[21];
        await controller.Network.InvokeAsync(() => controller.Network.OnTransmitted(node, new SendDataResult(true, ZWaveTransmitStatus.Ok))).WaitAsync(TestTimeouts.Default);
        var battery = node.Endpoints[0].GetAsync<BatteryReport>(new BatteryGet());
        await AsyncTestHelpers.WaitUntilAsync(() => CountBatteryFrames(simulator) == 1);
        var callbackId = simulator.Stick.ReceivedDataFrames.Single(frame => frame.Function == FunctionId.SendData).Payload[^1];

        // Act
        simulator.WakeUp(21);
        await AsyncTestHelpers.WaitUntilAsync(() => node.Endpoints[0].Supports(ZWaveCommandClassId.WakeUp));
        simulator.Stick.SendFrame(FrameType.Request, FunctionId.SendData, callbackId, (byte)ZWaveTransmitStatus.NoAck, 0x00, 0x02);
        var report = await battery.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(87, report.BatteryLevel);
        Assert.Equal(2, CountBatteryFrames(simulator));
    }

    [Fact]
    public async Task WhenAPlainReportCrossesAnAcknowledgedWakeUpNoMoreInformation_ThenTheNodeIsAsleep()
    {
        // Arrange
        var logger = new RecordingLogger();
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        var handler = simulator.Stick.RequestHandler!;
        // The sensor's last report reaches the host after the controller accepted Wake Up No More Information.
        simulator.Stick.RequestHandler = request =>
        {
            var frames = handler(request);
            return frames is not null && IsNoMoreInformation(request)
                ? [frames[0], FrameEncoder.Encode(FrameType.Request, FunctionId.ApplicationCommandHandler, [0x00, 21, 0x03, (byte)ZWaveCommandClassId.Battery, BatteryReport.CommandId, 80]), .. frames.Skip(1)]
                : frames;
        };
        await using var controller = await simulator.ConnectAsync(loggerFactory: new RecordingLoggerFactory(logger)).WaitAsync(TestTimeouts.Default);
        await WakeUpAndWaitForTheDelayAsync(simulator, controller.Nodes[21].Endpoints[0], logger);

        // Act
        simulator.Time.Advance(SendToSleepDelay);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[21].Status == ZWaveNodeStatus.Asleep);

        // Assert
        Assert.Equal(1, simulator.Stick.ReceivedDataFrames.Count(IsNoMoreInformation));
    }

    [Fact]
    public async Task WhenAWakeUpNotificationCrossesWakeUpNoMoreInformation_ThenTheNodeStaysAwakeAndIsSentToSleepAgain()
    {
        // Arrange
        var logger = new RecordingLogger();
        var node = SimulatedNodes.SleepingSensor(21);
        var simulator = new SimulatedController(node);
        var handler = simulator.Stick.RequestHandler!;
        var noMoreInformationCount = 0;
        // The sensor wakes up again right after it received the first Wake Up No More Information.
        simulator.Stick.RequestHandler = request =>
        {
            var frames = handler(request);
            if (frames is null || !IsNoMoreInformation(request) || Interlocked.Increment(ref noMoreInformationCount) != 1)
            {
                return frames;
            }

            node.IsAwake = true;
            return [frames[0], FrameEncoder.Encode(FrameType.Request, FunctionId.ApplicationCommandHandler, [0x00, 21, 0x02, (byte)ZWaveCommandClassId.WakeUp, WakeUpNotification.CommandId]), .. frames.Skip(1)];
        };
        await using var controller = await simulator.ConnectAsync(loggerFactory: new RecordingLoggerFactory(logger)).WaitAsync(TestTimeouts.Default);
        await WakeUpAndWaitForTheDelayAsync(simulator, controller.Nodes[21].Endpoints[0], logger);

        // Act
        simulator.Time.Advance(SendToSleepDelay);
        await simulator.Time.WaitForTimerAsync(SendToSleepDelay, occurrence: 2);
        var statusAfterFirst = controller.Nodes[21].Status;
        simulator.Time.Advance(SendToSleepDelay);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[21].Status == ZWaveNodeStatus.Asleep);

        // Assert
        Assert.Equal(ZWaveNodeStatus.Awake, statusAfterFirst);
        Assert.Equal(2, simulator.Stick.ReceivedDataFrames.Count(IsNoMoreInformation));
    }

    [Fact]
    public async Task WhenTheCallerCancelsWhileTheNodeIsAsleep_ThenTheRequestIsNeverWritten()
    {
        // Arrange
        var logger = new RecordingLogger();
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        await using var controller = await simulator.ConnectAsync(loggerFactory: new RecordingLoggerFactory(logger)).WaitAsync(TestTimeouts.Default);
        var endpoint = controller.Nodes[21].Endpoints[0];
        using var cancellation = new CancellationTokenSource();
        var battery = endpoint.GetAsync<BatteryReport>(new BatteryGet(), cancellationToken: cancellation.Token);
        var interval = endpoint.GetAsync<WakeUpIntervalReport>(new WakeUpIntervalGet());
        await WaitUntilARequestWaitsForTheWakeUpAsync(logger);

        // Act
        await cancellation.CancelAsync();
        simulator.WakeUp(21);
        await interval.WaitAsync(TestTimeouts.Default);
        await simulator.Time.WaitForTimerAsync(SendToSleepDelay);
        simulator.Time.Advance(SendToSleepDelay);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[21].Status == ZWaveNodeStatus.Asleep);

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => battery.WaitAsync(TestTimeouts.Default));
        Assert.Equal(new[] { typeof(WakeUpIntervalGet), typeof(WakeUpNoMoreInformation) }, simulator.Nodes[21].Received.Select(item => item.Command.GetType()));
    }

    [Fact]
    public async Task WhenTheControllerIsDisposedWhileARequestWaitsForTheWakeUp_ThenTheRequestFailsAndDisposalReturns()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var battery = controller.Nodes[21].Endpoints[0].GetAsync<BatteryReport>(new BatteryGet());
        await controller.Network.InvokeAsync(() => { }).WaitAsync(TestTimeouts.Default);

        // Act
        await controller.DisposeAsync().AsTask().WaitAsync(TestTimeouts.Default);
        var exception = await Record.ExceptionAsync(() => battery.WaitAsync(TestTimeouts.Default));

        // Assert
        Assert.IsType<ObjectDisposedException>(exception);
        Assert.Equal(0, CountBatteryFrames(simulator));
    }

    [Fact]
    public async Task WhenTheConnectionFailsWhileWaitingUntilTheNodeIsNotAsleep_ThenTheWaitFailsWithTheConnectionFailure()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var wait = controller.Nodes[21].SendQueue.WaitUntilNotAsleepAsync(CancellationToken.None);

        // Act
        simulator.Stick.FailReads(new IOException("Unplugged."));

        // Assert
        await Assert.ThrowsAsync<ZWaveConnectionException>(() => wait.WaitAsync(TestTimeouts.Default));
    }

    [Fact]
    public async Task WhenTheControllerIsDisposedWhileWaitingUntilTheNodeIsNotAsleep_ThenTheWaitFailsWithObjectDisposedException()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var wait = controller.Nodes[21].SendQueue.WaitUntilNotAsleepAsync(CancellationToken.None);

        // Act
        await controller.DisposeAsync().AsTask().WaitAsync(TestTimeouts.Default);

        // Assert
        await Assert.ThrowsAsync<ObjectDisposedException>(() => wait.WaitAsync(TestTimeouts.Default));
    }

    [Fact]
    public async Task WhenAnAsleepNodeIsPinged_ThenThePingIsSentAtOnce()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act
        var alive = await controller.Nodes[21].PingAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.False(alive);
        Assert.Equal(ZWaveNodeStatus.Asleep, controller.Nodes[21].Status);
    }

    [Fact]
    public async Task WhenARequestWaitsForTheWakeUp_ThenAPingIsStillSentAtOnce()
    {
        // Arrange
        var logger = new RecordingLogger();
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        await using var controller = await simulator.ConnectAsync(loggerFactory: new RecordingLoggerFactory(logger)).WaitAsync(TestTimeouts.Default);
        var node = controller.Nodes[21];
        var battery = node.Endpoints[0].GetAsync<BatteryReport>(new BatteryGet());
        await WaitUntilARequestWaitsForTheWakeUpAsync(logger);

        // Act
        var alive = await node.PingAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.False(alive);
        var sendData = Assert.Single(simulator.Stick.ReceivedDataFrames, frame => frame.Function == FunctionId.SendData);
        Assert.Equal((byte)ZWaveCommandClassId.NoOperation, sendData.Payload[2]);
        Assert.False(battery.IsCompleted);
        Assert.Equal(ZWaveNodeStatus.Asleep, node.Status);
    }

    [Fact]
    public async Task WhenAWakeUpNotificationComesFromANodeWithoutWakeUp_ThenTheCommandClassIsAddedInVersionOne()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act
        simulator.WakeUp(21);

        // Assert: the command class is added before the status changes, so both are awaited.
        await AsyncTestHelpers.WaitUntilAsync(() =>
            controller.Nodes[21].Endpoints[0].Supports(ZWaveCommandClassId.WakeUp) && controller.Nodes[21].Status == ZWaveNodeStatus.Awake);
        Assert.Equal(1, controller.Nodes[21].Endpoints[0].SupportedCommandClasses[ZWaveCommandClassId.WakeUp]);
    }

    [Fact]
    public async Task WhenTheNodeIsNotActive_ThenNoWakeUpNoMoreInformationIsSent()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        await using var controller = await simulator.ConnectAsync(new ZWaveControllerOptions { ActiveNodeIds = new HashSet<byte>() }).WaitAsync(TestTimeouts.Default);

        // Act
        simulator.WakeUp(21);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[21].Status == ZWaveNodeStatus.Awake);
        await controller.Network.InvokeAsync(() => { }).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.DoesNotContain(simulator.Time.Timers, timer => timer.DueTime == SendToSleepDelay);
        Assert.Empty(simulator.Nodes[21].Received);
    }

    [Fact]
    public async Task WhenTheRootEndpointDoesNotSupportWakeUp_ThenNoWakeUpNoMoreInformationIsSent()
    {
        // Arrange
        var logger = new RecordingLogger();
        var simulator = new SimulatedController(new SimulatedNode(30, SimulatedNodes.SleepingSensorProtocolInfo, ZWaveCommandClassId.Battery) { IsAwake = true });
        await using var controller = await simulator.ConnectAsync(loggerFactory: new RecordingLoggerFactory(logger)).WaitAsync(TestTimeouts.Default);
        var node = controller.Nodes[30];

        // Act
        var acknowledged = await node.PingAsync().WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => logger.Entries.Any(entry => entry.Message == "Node 30 does not support Wake Up, so it is not sent back to sleep."));

        // Assert
        Assert.True(acknowledged);
        Assert.Equal(ZWaveNodeStatus.Awake, node.Status);
        Assert.DoesNotContain(simulator.Time.Timers, timer => timer.DueTime == SendToSleepDelay);
        Assert.Equal(ZWaveCommandClassId.NoOperation, Assert.Single(simulator.Nodes[30].Received).Command.CommandClass);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenAWakeUpSignalShowsThatAnAwakeNodeSupportsWakeUp_ThenItIsSentToSleep(bool isNodeInformation)
    {
        // Arrange: the ping makes the node awake before anything says that it supports Wake Up.
        var logger = new RecordingLogger();
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        simulator.Nodes[21].IsAwake = true;
        await using var controller = await simulator.ConnectAsync(loggerFactory: new RecordingLoggerFactory(logger)).WaitAsync(TestTimeouts.Default);
        var node = controller.Nodes[21];
        await node.PingAsync().WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => logger.Entries.Any(entry => entry.Message == "Node 21 does not support Wake Up, so it is not sent back to sleep."));

        // Act
        if (isNodeInformation)
        {
            simulator.Stick.SendFrame(FrameType.Request, FunctionId.ApplicationUpdate, [ApplicationUpdateType.NodeInfoReceived, 21, .. simulator.Nodes[21].NodeInformation]);
        }
        else
        {
            simulator.WakeUp(21);
        }

        await simulator.Time.WaitForTimerAsync(SendToSleepDelay);
        simulator.Time.Advance(SendToSleepDelay);
        await AsyncTestHelpers.WaitUntilAsync(() => node.Status == ZWaveNodeStatus.Asleep);

        // Assert
        Assert.IsType<WakeUpNoMoreInformation>(simulator.Nodes[21].Received[^1].Command);
    }

    [Fact]
    public async Task WhenTheNodeIsKeptAwake_ThenNoWakeUpNoMoreInformationIsSent()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var node = controller.Nodes[21];
        await controller.Network.InvokeAsync(() => node.State = node.State with { KeepAwakeCount = 1 }).WaitAsync(TestTimeouts.Default);

        // Act
        simulator.WakeUp(21);
        await AsyncTestHelpers.WaitUntilAsync(() => node.Status == ZWaveNodeStatus.Awake);
        await controller.Network.InvokeAsync(() => { }).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.DoesNotContain(simulator.Time.Timers, timer => timer.DueTime == SendToSleepDelay);
        Assert.Empty(simulator.Nodes[21].Received);
    }

    // A wake-up that finds the queue idle can start two send-to-sleep delays: the queue sees the new status and starts one,
    // which the nudge of the same wake-up then ends. While a request waits, the queue takes the nudge before it is idle
    // again, so only one starts and advancing the clock once always reaches it.
    private static Task WaitUntilARequestWaitsForTheWakeUpAsync(RecordingLogger logger) =>
        AsyncTestHelpers.WaitUntilAsync(() => logger.Entries.Any(entry => entry.Message == "Node 21 is asleep; its next command waits for its wake-up."));

    // Wakes node 21 up for one request and returns once the only send-to-sleep delay started.
    private static async Task WakeUpAndWaitForTheDelayAsync(SimulatedController simulator, ZWaveEndpoint endpoint, RecordingLogger logger)
    {
        var interval = endpoint.GetAsync<WakeUpIntervalReport>(new WakeUpIntervalGet());
        await WaitUntilARequestWaitsForTheWakeUpAsync(logger);
        simulator.WakeUp(21);
        await interval.WaitAsync(TestTimeouts.Default);
        await simulator.Time.WaitForTimerAsync(SendToSleepDelay);
    }

    private static bool IsNoMoreInformation(DataFrame frame) =>
        frame.Function == FunctionId.SendData && frame.Payload[2] == (byte)ZWaveCommandClassId.WakeUp && frame.Payload[3] == WakeUpNoMoreInformation.CommandId;

    private static int CountBatteryFrames(SimulatedController simulator) =>
        simulator.Stick.ReceivedDataFrames.Count(frame => frame.Function == FunctionId.SendData && frame.Payload[2] == (byte)ZWaveCommandClassId.Battery);
}
