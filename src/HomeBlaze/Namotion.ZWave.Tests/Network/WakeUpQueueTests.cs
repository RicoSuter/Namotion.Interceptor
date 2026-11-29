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
        await AsyncTestHelpers.WaitUntilAsync(() => logger.Entries.Any(entry => entry.Message == "Node 21 is asleep; its next command waits for its wake-up."));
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
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var battery = controller.Nodes[21].Endpoints[0].GetAsync<BatteryReport>(new BatteryGet());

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
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var endpoint = controller.Nodes[21].Endpoints[0];
        simulator.WakeUp(21);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[21].Status == ZWaveNodeStatus.Awake);
        await simulator.Time.WaitForTimerAsync(SendToSleepDelay);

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
        Assert.Equal(new[] { typeof(BatteryGet), typeof(WakeUpNoMoreInformation) }, simulator.Nodes[21].Received.Select(item => item.Command.GetType()));
    }

    [Fact]
    public async Task WhenANodeThatCanSleepDoesNotAcknowledge_ThenItIsAsleepAndTheRequestIsWrittenAgainAfterTheWakeUp()
    {
        // Arrange
        var node = SimulatedNodes.SleepingSensor(21);
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        await controller.Network.InvokeAsync(() => controller.Network.OnTransmitted(controller.Nodes[21])).WaitAsync(TestTimeouts.Default);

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
        await network.InvokeAsync(() => network.OnTransmitted(node)).WaitAsync(TestTimeouts.Default);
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
    public async Task WhenTheCallerCancelsWhileTheNodeIsAsleep_ThenTheRequestIsNeverWritten()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        using var cancellation = new CancellationTokenSource();
        var battery = controller.Nodes[21].Endpoints[0].GetAsync<BatteryReport>(new BatteryGet(), cancellationToken: cancellation.Token);

        // Act
        await cancellation.CancelAsync();
        simulator.WakeUp(21);
        await simulator.Time.WaitForTimerAsync(SendToSleepDelay);
        simulator.Time.Advance(SendToSleepDelay);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[21].Status == ZWaveNodeStatus.Asleep);

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => battery.WaitAsync(TestTimeouts.Default));
        Assert.IsType<WakeUpNoMoreInformation>(Assert.Single(simulator.Nodes[21].Received).Command);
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
    public async Task WhenAWakeUpNotificationComesFromANodeWithoutWakeUp_ThenTheCommandClassIsAddedInVersionOne()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act
        simulator.WakeUp(21);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[21].Endpoints[0].Supports(ZWaveCommandClassId.WakeUp));
        Assert.Equal(1, controller.Nodes[21].Endpoints[0].SupportedCommandClasses[ZWaveCommandClassId.WakeUp]);
        Assert.Equal(ZWaveNodeStatus.Awake, controller.Nodes[21].Status);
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

    private static int CountBatteryFrames(SimulatedController simulator) =>
        simulator.Stick.ReceivedDataFrames.Count(frame => frame.Function == FunctionId.SendData && frame.Payload[2] == (byte)ZWaveCommandClassId.Battery);
}
