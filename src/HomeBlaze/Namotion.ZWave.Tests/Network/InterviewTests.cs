using System.Collections.Concurrent;
using Namotion.Interceptor.Testing;
using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.Network;
using Namotion.ZWave.SerialApi;
using Namotion.ZWave.Tests.Testing.Simulation;

namespace Namotion.ZWave.Tests.Network;

public class InterviewTests
{
    private static readonly TimeSpan SendToSleepDelay = TimeSpan.FromMilliseconds(250);

    [Fact]
    public async Task WhenAListeningNodeIsInterviewed_ThenItIsPingedAskedForItsNodeInformationAndCompletesEveryStage()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var stages = new ConcurrentQueue<ZWaveInterviewStage>();

        // Act
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.InterviewStageChanged += (_, args) => { if (args.Node.Id == 20) stages.Enqueue(args.Stage); };
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => stages.Contains(ZWaveInterviewStage.Complete));

        // Assert
        Assert.Equal(ZWaveCommandClassId.NoOperation, simulator.Nodes[20].Received[0].Command.CommandClass);
        Assert.Contains(simulator.Stick.ReceivedDataFrames, frame => frame.Function == FunctionId.RequestNodeInfo && frame.Payload[0] == 20);
        Assert.True(controller.Nodes[20].Endpoints[0].Supports(ZWaveCommandClassId.SwitchBinary));
        Assert.Equal(ZWaveNodeStatus.Alive, controller.Nodes[20].Status);
        Assert.Equal(new[] { ZWaveInterviewStage.NodeInfo, ZWaveInterviewStage.CommandClasses, ZWaveInterviewStage.DeviceDatabase, ZWaveInterviewStage.Complete }, stages);
    }

    [Fact]
    public async Task WhenTheInterviewPingsANode_ThenThePingMaySearchRoutesWhileAnExplicitPingIsSentWithAcknowledgementOnly()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20), SimulatedNodes.BinarySwitch(21));
        await using var controller = await simulator.ConnectAsync(new ZWaveControllerOptions { ActiveNodeIds = new HashSet<byte> { 20 } }).WaitAsync(TestTimeouts.Default);

        // Act
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].InterviewStage == ZWaveInterviewStage.Complete);
        await controller.Nodes[21].PingAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(new byte[] { 0x25 }, GetPingTransmitOptions(simulator, 20));
        Assert.Equal(new byte[] { 0x01 }, GetPingTransmitOptions(simulator, 21));
    }

    [Fact]
    public async Task WhenTheControllerIsConnected_ThenEveryOtherNodeIsAtTheProtocolInfoStage()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20), SimulatedNodes.SleepingSensor(21));

        // Act
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(ZWaveInterviewStage.ProtocolInfo, controller.Nodes[20].InterviewStage);
        Assert.Equal(ZWaveInterviewStage.ProtocolInfo, controller.Nodes[21].InterviewStage);
    }

    [Fact]
    public async Task WhenTheOwnNodeIsInitialized_ThenItIsCompleteWithoutAnyFrameToIt()
    {
        // Arrange
        var simulator = new SimulatedController();

        // Act
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[1].InterviewStage == ZWaveInterviewStage.Complete);

        // Assert
        Assert.DoesNotContain(simulator.Stick.ReceivedDataFrames, frame => frame.Function is FunctionId.SendData or FunctionId.RequestNodeInfo);
    }

    [Fact]
    public async Task WhenADeadListeningNodeIsInterviewed_ThenOnePingIsSentAndTheInterviewStopsUntilTheNodeIsAlive()
    {
        // Arrange
        var node = SimulatedNodes.Dead(9);
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[9].Status == ZWaveNodeStatus.Dead);
        var framesWhileDead = simulator.Stick.ReceivedDataFrames.Count(frame => frame.Function == FunctionId.SendData);

        // Act
        node.IsDead = false;
        simulator.SendCommand(9, new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.Off });
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[9].InterviewStage == ZWaveInterviewStage.Complete);

        // Assert
        Assert.Equal(1, framesWhileDead);
        Assert.Contains(simulator.Stick.ReceivedDataFrames, frame => frame.Function == FunctionId.RequestNodeInfo && frame.Payload[0] == 9);
    }

    [Fact]
    public async Task WhenADeadNodeIsAliveAgainBeforeItsInterviewHandledTheFailure_ThenTheInterviewStartsAgainAtOnce()
    {
        // Arrange
        var node = SimulatedNodes.Dead(9);
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        // On the dispatch loop, so that the frame is handled before the interview learns that its ping failed.
        controller.NodeStatusChanged += (_, args) =>
        {
            if (args.Node.Id == 9 && args.Status == ZWaveNodeStatus.Dead)
            {
                node.IsDead = false;
                simulator.SendCommand(9, new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.Off });
            }
        };

        // Act
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[9].InterviewStage == ZWaveInterviewStage.Complete);

        // Assert
        Assert.Equal(ZWaveNodeStatus.Alive, controller.Nodes[9].Status);
        Assert.DoesNotContain(simulator.Time.Timers, timer => timer.DueTime == TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task WhenAnAttemptFails_ThenTheNextStartsAfterFiveSecondsAndResumesAtTheFailedStage()
    {
        // Arrange
        var node = SimulatedNodes.BinarySwitch(20);
        var simulator = new SimulatedController(node);
        simulator.RejectedRequestNodeInfo = 1;
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();

        // Act
        await simulator.Time.WaitForTimerAsync(TimeSpan.FromSeconds(5));
        var stageAfterFailure = controller.Nodes[20].InterviewStage;
        simulator.Time.Advance(TimeSpan.FromSeconds(5));
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].InterviewStage == ZWaveInterviewStage.Complete);

        // Assert
        Assert.Equal(ZWaveInterviewStage.ProtocolInfo, stageAfterFailure);
        Assert.Equal(2, simulator.Stick.ReceivedDataFrames.Count(frame => frame.Function == FunctionId.RequestNodeInfo));
        Assert.Single(simulator.Nodes[20].Received, item => item.Command.CommandClass == ZWaveCommandClassId.NoOperation);
    }

    [Fact]
    public async Task WhenEveryAttemptFails_ThenTheInterviewGivesUpAfterFiveAttempts()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20)) { RejectedRequestNodeInfo = int.MaxValue };
        // So that no response or callback timer has the due time of a retry delay.
        var options = new ZWaveControllerOptions { ResponseTimeout = TimeSpan.FromSeconds(9), CallbackTimeout = TimeSpan.FromSeconds(40), SendDataAbortTimeout = TimeSpan.FromSeconds(33) };
        await using var controller = await simulator.ConnectAsync(options).WaitAsync(TestTimeouts.Default);
        controller.StartInterview();

        // Act
        for (var attempt = 1; attempt <= 4; attempt++)
        {
            var delay = TimeSpan.FromSeconds(Math.Min(30, attempt * 5));
            await simulator.Time.WaitForTimerAsync(delay);
            simulator.Time.Advance(delay);
        }

        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].State.InterviewOutcome is not null);

        // Assert
        Assert.Equal(InterviewOutcome.GaveUp, controller.Nodes[20].State.InterviewOutcome);
        Assert.Equal(5, simulator.Stick.ReceivedDataFrames.Count(frame => frame.Function == FunctionId.RequestNodeInfo));
        Assert.DoesNotContain(simulator.Time.Timers, timer => timer.DueTime == TimeSpan.FromSeconds(25));
        Assert.Equal(ZWaveInterviewStage.ProtocolInfo, controller.Nodes[20].InterviewStage);
    }

    [Fact]
    public async Task WhenANodeDeadBeforeItsInterviewAnswersThePingButEveryAttemptFails_ThenItGetsFiveAttempts()
    {
        // Arrange
        var node = SimulatedNodes.BinarySwitch(20);
        node.IsDead = true;
        var simulator = new SimulatedController(node) { RejectedRequestNodeInfo = int.MaxValue };
        // So that no response or callback timer has the due time of a retry delay.
        var options = new ZWaveControllerOptions { ResponseTimeout = TimeSpan.FromSeconds(9), CallbackTimeout = TimeSpan.FromSeconds(40), SendDataAbortTimeout = TimeSpan.FromSeconds(33) };
        await using var controller = await simulator.ConnectAsync(options).WaitAsync(TestTimeouts.Default);
        Assert.False(await controller.Nodes[20].PingAsync().WaitAsync(TestTimeouts.Default));
        node.IsDead = false;

        // Act
        controller.StartInterview();
        for (var attempt = 1; attempt <= 4; attempt++)
        {
            var delay = TimeSpan.FromSeconds(Math.Min(30, attempt * 5));
            await simulator.Time.WaitForTimerAsync(delay);
            simulator.Time.Advance(delay);
        }

        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].State.InterviewOutcome is not null);

        // Assert
        Assert.Equal(InterviewOutcome.GaveUp, controller.Nodes[20].State.InterviewOutcome);
        Assert.Equal(5, simulator.Stick.ReceivedDataFrames.Count(frame => frame.Function == FunctionId.RequestNodeInfo));
    }

    [Fact]
    public async Task WhenAListeningNodeWaitsForItsNextAttempt_ThenTheNextListeningNodeWaitsInNodeIdOrder()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(22), SimulatedNodes.BinarySwitch(20)) { RejectedRequestNodeInfo = 1 };
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();

        // Act
        await simulator.Time.WaitForTimerAsync(TimeSpan.FromSeconds(5));
        var framesToTheSecondNode = simulator.Stick.ReceivedDataFrames.Count(frame => frame.Function is FunctionId.SendData or FunctionId.RequestNodeInfo && frame.Payload[0] == 22);
        simulator.Time.Advance(TimeSpan.FromSeconds(5));
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[22].InterviewStage == ZWaveInterviewStage.Complete);

        // Assert
        Assert.Equal(0, framesToTheSecondNode);
        Assert.Equal(
            new byte[] { 20, 20, 22 },
            simulator.Stick.ReceivedDataFrames.Where(frame => frame.Function == FunctionId.RequestNodeInfo).Select(frame => frame.Payload[0]));
    }

    [Fact]
    public async Task WhenASleepingNodeWakesUp_ThenItIsInterviewedAndSentBackToSleepAfterTheInterview()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        var framesBeforeWakeUp = simulator.Stick.ReceivedDataFrames.Count(frame => frame.Function is FunctionId.SendData or FunctionId.RequestNodeInfo);

        // Act
        simulator.WakeUp(21);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[21].InterviewStage == ZWaveInterviewStage.Complete);
        await simulator.Time.WaitForTimerAsync(SendToSleepDelay);
        simulator.Time.Advance(SendToSleepDelay);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[21].Status == ZWaveNodeStatus.Asleep);

        // Assert
        Assert.Equal(0, framesBeforeWakeUp);
        Assert.IsType<WakeUpNoMoreInformation>(simulator.Nodes[21].Received[^1].Command);
    }

    [Fact]
    public async Task WhenASleepingNodeDoesNotAnswerTheNodeInformationRequest_ThenItIsAsleepAndAskedAgainAfterItsWakeUp()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var node = controller.Nodes[21];
        // The controller believes the node is awake, but the node sleeps, so the request fails.
        await controller.Network.InvokeAsync(() => controller.Network.OnTransmitted(node)).WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => node.Status == ZWaveNodeStatus.Asleep);
        var requestsWhileAsleep = simulator.Stick.ReceivedDataFrames.Count(frame => frame.Function == FunctionId.RequestNodeInfo);

        // Act
        simulator.WakeUp(21);
        await AsyncTestHelpers.WaitUntilAsync(() => node.InterviewStage == ZWaveInterviewStage.Complete);

        // Assert
        Assert.Equal(1, requestsWhileAsleep);
        Assert.Equal(2, simulator.Stick.ReceivedDataFrames.Count(frame => frame.Function == FunctionId.RequestNodeInfo));
        Assert.DoesNotContain(simulator.Time.Timers, timer => timer.DueTime == TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task WhenTheNodeIsNotActive_ThenItIsNotInterviewed()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20), SimulatedNodes.Dead(9));

        // Act
        await using var controller = await simulator.ConnectAsync(new ZWaveControllerOptions { ActiveNodeIds = new HashSet<byte> { 20 } }).WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].InterviewStage == ZWaveInterviewStage.Complete);

        // Assert
        Assert.DoesNotContain(simulator.Stick.ReceivedDataFrames, frame => frame.Function != FunctionId.GetNodeProtocolInfo && frame.Payload.Length > 0 && frame.Payload[0] == 9);
        Assert.Equal(ZWaveInterviewStage.ProtocolInfo, controller.Nodes[9].InterviewStage);
    }

    [Fact]
    public async Task WhenTheNodeInformationDisagreesWithTheProtocolInfo_ThenTheNodeInformationWins()
    {
        // Arrange
        var node = new SimulatedNode(20, [0xD3, 0x9C, 0x01, 0x04, 0x11, 0x01], ZWaveCommandClassId.SwitchBinary);
        var simulator = new SimulatedController(node);
        // The controller's memory says generic 0x10; the node itself says 0x11.
        simulator.ProtocolInfoOverrides[20] = SimulatedNodes.ListeningSwitchProtocolInfo;

        // Act
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].InterviewStage >= ZWaveInterviewStage.NodeInfo);

        // Assert
        Assert.Equal(0x11, controller.Nodes[20].ProtocolInfo.GenericDeviceClass);
        Assert.Equal(2, simulator.Stick.ReceivedDataFrames.Count(frame => frame.Function == FunctionId.GetNodeProtocolInfo && frame.Payload[0] == 20));
    }

    [Fact]
    public async Task WhenStartInterviewIsCalledTwice_ThenEachNodeIsInterviewedOnce()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act
        controller.StartInterview();
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].InterviewStage == ZWaveInterviewStage.Complete);
        await controller.Network.InvokeAsync(() => { }).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Single(simulator.Stick.ReceivedDataFrames, frame => frame.Function == FunctionId.RequestNodeInfo);
    }

    [Fact]
    public async Task WhenTheControllerIsDisposed_ThenStartInterviewThrows()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        await controller.DisposeAsync().AsTask().WaitAsync(TestTimeouts.Default);

        // Act & Assert
        Assert.Throws<ObjectDisposedException>(controller.StartInterview);
    }

    [Fact]
    public async Task WhenTheControllerIsDisposedWhileAnInterviewWaitsForTheWakeUp_ThenTheDisposalCompletes()
    {
        // Arrange
        var logger = new RecordingLogger();
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21), SimulatedNodes.BinarySwitch(20)) { RejectedRequestNodeInfo = 1 };
        var controller = await simulator.ConnectAsync(loggerFactory: new RecordingLoggerFactory(logger)).WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await simulator.Time.WaitForTimerAsync(TimeSpan.FromSeconds(5));

        // Act
        await controller.DisposeAsync().AsTask().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(ZWaveInterviewStage.ProtocolInfo, controller.Nodes[21].InterviewStage);
        Assert.DoesNotContain(logger.Entries, entry => entry.Level >= Microsoft.Extensions.Logging.LogLevel.Error);
    }

    [Fact]
    public async Task WhenTheConnectionFailsWhileASleepingNodesInterviewWaitsForTheWakeUp_ThenNoErrorIsLogged()
    {
        // Arrange
        var logger = new RecordingLogger();
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        var controller = await simulator.ConnectAsync(loggerFactory: new RecordingLoggerFactory(logger)).WaitAsync(TestTimeouts.Default);
        // Believed awake, so that RequestNodeInfo fails and the interview waits for the wake-up in WaitUntilNotAsleepAsync.
        await controller.Network.InvokeAsync(() => controller.Network.OnTransmitted(controller.Nodes[21])).WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[21].Status == ZWaveNodeStatus.Asleep);

        // Act
        simulator.Stick.FailReads(new IOException("Unplugged."));
        await Assert.ThrowsAsync<ZWaveConnectionException>(() => controller.Completion.WaitAsync(TestTimeouts.Default));
        await controller.DisposeAsync().AsTask().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Empty(logger.Errors);
    }

    // The transmit options of each No Operation sent to the node with SendData: node ID, length, command, options, callback ID.
    private static byte[] GetPingTransmitOptions(SimulatedController simulator, byte nodeId) =>
    [
        .. simulator.Stick.ReceivedDataFrames
            .Where(frame => frame.Function == FunctionId.SendData && frame.Payload[0] == nodeId && frame.Payload[1] == 1 && frame.Payload[2] == (byte)ZWaveCommandClassId.NoOperation)
            .Select(frame => frame.Payload[3])
    ];
}
