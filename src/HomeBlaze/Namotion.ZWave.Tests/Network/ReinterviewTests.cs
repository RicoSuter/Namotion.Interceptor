using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Testing;
using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.Network;
using Namotion.ZWave.SerialApi;
using Namotion.ZWave.Tests.Testing.Simulation;

namespace Namotion.ZWave.Tests.Network;

public class ReinterviewTests
{
    private static readonly TimeSpan SendToSleepDelay = TimeSpan.FromMilliseconds(250);

    [Fact]
    public async Task WhenACompleteNodeIsReinterviewed_ThenItIsInterviewedFromTheStartAndItsValuesAreReadAgain()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].State.IsDynamicRefreshDone);
        var stages = new ConcurrentQueue<ZWaveInterviewStage>();
        controller.InterviewStageChanged += (_, args) => { if (args.Node.Id == 20) stages.Enqueue(args.Stage); };

        // Act
        var outcome = await controller.Nodes[20].ReinterviewAsync().WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => simulator.Nodes[20].Received.Count(item => item.Command is SwitchBinaryGet) == 2);

        // Assert
        Assert.Equal(ZWaveInterviewOutcome.Complete, outcome);
        Assert.Equal(new[] { ZWaveInterviewStage.ProtocolInfo, ZWaveInterviewStage.NodeInfo, ZWaveInterviewStage.CommandClasses, ZWaveInterviewStage.DeviceDatabase, ZWaveInterviewStage.Complete }, stages);
        Assert.Equal(2, simulator.Stick.ReceivedDataFrames.Count(frame => frame.Function == FunctionId.RequestNodeInfo));
        Assert.Equal(2, simulator.Nodes[20].Received.Count(item => item.Command is ManufacturerSpecificGet));
        Assert.Equal("ZW090", controller.Nodes[20].DeviceDescription?.Label);
        Assert.True(controller.Nodes[20].Endpoints[0].Supports(ZWaveCommandClassId.SwitchBinary));
    }

    [Fact]
    public async Task WhenANodeIsReinterviewed_ThenItsFactsAreDiscardedUntilTheInterviewReadsThemAgain()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.MultiChannelSwitch(30));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[30].State.IsDynamicRefreshDone);
        var node = controller.Nodes[30];
        var endpoint = node.Endpoints[1];
        simulator.RejectedRequestNodeInfo = 1;

        // Act
        var reinterview = node.ReinterviewAsync();
        await simulator.Time.WaitForTimerAsync(TimeSpan.FromSeconds(5));
        var stageWhileWaiting = node.InterviewStage;
        var endpointsWhileWaiting = node.Endpoints.Length;
        var reportsWhileWaiting = node.Endpoints[0].CapabilityReports.Length;
        var descriptionWhileWaiting = node.DeviceDescription;
        simulator.Time.Advance(TimeSpan.FromSeconds(5));
        await reinterview.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(ZWaveInterviewStage.ProtocolInfo, stageWhileWaiting);
        Assert.Equal(1, endpointsWhileWaiting);
        Assert.Equal(0, reportsWhileWaiting);
        Assert.Null(descriptionWhileWaiting);
        Assert.Equal(3, node.Endpoints.Length);
        Assert.Same(endpoint, node.Endpoints[1]);
        Assert.True(endpoint.Supports(ZWaveCommandClassId.SwitchBinary));
    }

    [Fact]
    public async Task WhenANodeIsReinterviewed_ThenWhetherTheControllerIsInItsLifelineIsUnknownUntilTheInterviewReadsTheLifelineAgain()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.ZWavePlusSwitchWithLifeline(20, maxNodes: 5, 7));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].State.IsDynamicRefreshDone);
        var node = controller.Nodes[20];
        var isControllerInLifelineBefore = node.IsControllerInLifeline;
        simulator.RejectedRequestNodeInfo = 1;

        // Act
        var reinterview = node.ReinterviewAsync();
        await simulator.Time.WaitForTimerAsync(TimeSpan.FromSeconds(5));
        var isControllerInLifelineWhileWaiting = node.IsControllerInLifeline;
        simulator.Time.Advance(TimeSpan.FromSeconds(5));
        await reinterview.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.True(isControllerInLifelineBefore);
        Assert.Null(isControllerInLifelineWhileWaiting);
        Assert.True(node.IsControllerInLifeline);
        Assert.Single(simulator.Nodes[20].Received, item => item.Command is AssociationSet);
    }

    [Fact]
    public async Task WhenANodeThatGaveUpIsReinterviewed_ThenItGetsFreshAttemptsAndCompletes()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20)) { RejectedRequestNodeInfo = int.MaxValue };
        await using var controller = await simulator.ConnectAsync(InterviewRetries.DistinctTimeouts).WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await InterviewRetries.AdvanceThroughDelaysAsync(simulator);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].InterviewOutcome == ZWaveInterviewOutcome.GivenUp);
        simulator.RejectedRequestNodeInfo = 0;

        // Act
        var outcome = await controller.Nodes[20].ReinterviewAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(ZWaveInterviewOutcome.Complete, outcome);
        Assert.Equal(ZWaveInterviewStage.Complete, controller.Nodes[20].InterviewStage);
    }

    [Fact]
    public async Task WhenTheReinterviewGivesUp_ThenItsTaskCompletesWithGivenUp()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var controller = await simulator.ConnectAsync(InterviewRetries.DistinctTimeouts).WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].State.IsDynamicRefreshDone);
        simulator.RejectedRequestNodeInfo = int.MaxValue;

        // Act
        var reinterview = controller.Nodes[20].ReinterviewAsync();
        await InterviewRetries.AdvanceThroughDelaysAsync(simulator);
        var outcome = await reinterview.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(ZWaveInterviewOutcome.GivenUp, outcome);
        Assert.Equal(ZWaveInterviewOutcome.GivenUp, controller.Nodes[20].InterviewOutcome);
        Assert.Equal(ZWaveInterviewStage.ProtocolInfo, controller.Nodes[20].InterviewStage);
    }

    [Fact]
    public async Task WhenASleepingNodeIsReinterviewed_ThenItsInterviewWaitsForItsNextWakeUp()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        await InterviewUntilAsleepAsync(simulator, controller, 21);
        var framesBefore = simulator.Stick.ReceivedDataFrames.Count;

        // Act
        var reinterview = controller.Nodes[21].ReinterviewAsync();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[21].InterviewOutcome == ZWaveInterviewOutcome.WaitingForNode);
        var framesWhileAsleep = simulator.Stick.ReceivedDataFrames.Count - framesBefore;
        simulator.WakeUp(21);
        var outcome = await reinterview.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(0, framesWhileAsleep);
        Assert.Equal(ZWaveInterviewOutcome.Complete, outcome);
        Assert.Equal(2, simulator.Nodes[21].Received.Count(item => item.Command is WakeUpIntervalGet));
    }

    [Fact]
    public async Task WhenTheWaitForTheReinterviewIsCanceled_ThenTheInterviewStillRuns()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        await InterviewUntilAsleepAsync(simulator, controller, 21);
        using var cancellation = new CancellationTokenSource();
        var reinterview = controller.Nodes[21].ReinterviewAsync(cancellation.Token);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[21].InterviewOutcome == ZWaveInterviewOutcome.WaitingForNode);

        // Act
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reinterview.WaitAsync(TestTimeouts.Default));
        simulator.WakeUp(21);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[21].InterviewOutcome == ZWaveInterviewOutcome.Complete);

        // Assert
        Assert.Equal(2, simulator.Stick.ReceivedDataFrames.Count(frame => frame.Function == FunctionId.RequestNodeInfo));
    }

    [Fact]
    public async Task WhenANodeIsReinterviewedWhileItsInterviewWaitsForTheWakeUp_ThenItIsInterviewedOnceFromTheStart()
    {
        // Arrange
        var logger = new RecordingLogger();
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        await using var controller = await simulator.ConnectAsync(loggerFactory: new RecordingLoggerFactory(logger)).WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[21].InterviewOutcome == ZWaveInterviewOutcome.WaitingForNode);

        // Holds the dispatch loop, so that the first reinterview cannot discard the node's facts before the second joins it.
        var gate = new TaskCompletionSource();
        var held = controller.Network.InvokeAsync(() => gate.Task.Wait(TestTimeouts.Default));

        // Act
        var reinterview = controller.Nodes[21].ReinterviewAsync();
        var joined = controller.Nodes[21].ReinterviewAsync();
        gate.SetResult();
        await held.WaitAsync(TestTimeouts.Default);
        simulator.WakeUp(21);
        var outcome = await reinterview.WaitAsync(TestTimeouts.Default);
        var joinedOutcome = await joined.WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[21].State.IsDynamicRefreshDone);

        // Assert
        Assert.Equal(ZWaveInterviewOutcome.Complete, outcome);
        Assert.Equal(ZWaveInterviewOutcome.Complete, joinedOutcome);
        Assert.Single(logger.Entries, entry => entry.Message == "Node 21 is interviewed again from the start.");
        Assert.Single(simulator.Stick.ReceivedDataFrames, frame => frame.Function == FunctionId.RequestNodeInfo);
        Assert.Single(simulator.Nodes[21].Received, item => item.Command is ManufacturerSpecificGet);
    }

    [Fact]
    public async Task WhenAListeningNodeIsReinterviewedWhileAnotherWaitsForItsNextAttempt_ThenItWaitsAndTheOtherInterviewContinues()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20), SimulatedNodes.BinarySwitch(22));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].State.IsDynamicRefreshDone && controller.Nodes[22].State.IsDynamicRefreshDone);
        simulator.RejectedRequestNodeInfo = 1;
        var other = controller.Nodes[22].ReinterviewAsync();
        await simulator.Time.WaitForTimerAsync(TimeSpan.FromSeconds(5));

        // Act
        var reinterview = controller.Nodes[20].ReinterviewAsync();
        await controller.Network.InvokeAsync(() => { }).WaitAsync(TestTimeouts.Default);
        var framesToTheNodeWhileWaiting = simulator.Stick.ReceivedDataFrames.Count(frame => frame.Function == FunctionId.RequestNodeInfo && frame.Payload[0] == 20);
        simulator.Time.Advance(TimeSpan.FromSeconds(5));
        await Task.WhenAll(other, reinterview).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(1, framesToTheNodeWhileWaiting);
        Assert.Equal(
            new byte[] { 20, 22, 22, 22, 20 },
            simulator.Stick.ReceivedDataFrames.Where(frame => frame.Function == FunctionId.RequestNodeInfo).Select(frame => frame.Payload[0]));
        Assert.Equal(2, simulator.Nodes[22].Received.Count(item => item.Command is ManufacturerSpecificGet));
    }

    [Fact]
    public async Task WhenACompleteNodeIsReinterviewed_ThenTheStageChangeToProtocolInfoIsRaisedBeforeTheOutcomeChange()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].State.IsDynamicRefreshDone);
        var events = new ConcurrentQueue<string>();
        controller.InterviewStageChanged += (_, args) => events.Enqueue($"stage {args.Stage}");
        controller.InterviewOutcomeChanged += (_, args) => events.Enqueue($"outcome {args.Outcome}");

        // Act
        await controller.Nodes[20].ReinterviewAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(
            new[] { "stage ProtocolInfo", "outcome InProgress", "stage NodeInfo", "stage CommandClasses", "stage DeviceDatabase", "stage Complete", "outcome Complete" },
            events);
    }

    [Fact]
    public async Task WhenANodeThatGaveUpIsReinterviewedBehindAnotherNodesRetryDelay_ThenItsOutcomeIsInProgressWhileQueued()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20), SimulatedNodes.BinarySwitch(22)) { RejectedRequestNodeInfo = int.MaxValue };
        await using var controller = await simulator.ConnectAsync(InterviewRetries.DistinctTimeouts).WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await InterviewRetries.AdvanceThroughDelaysAsync(simulator);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].InterviewOutcome == ZWaveInterviewOutcome.GivenUp);
        var outcomes = new ConcurrentQueue<ZWaveInterviewOutcome>();
        controller.InterviewOutcomeChanged += (_, args) => { if (args.Node.Id == 20) outcomes.Enqueue(args.Outcome); };

        // Node 22 waits for its second attempt, so the reinterview of node 20 waits in the listening queue behind it.
        await simulator.Time.WaitForTimerAsync(TimeSpan.FromSeconds(5), occurrence: 2);

        // Act
        var reinterview = controller.Nodes[20].ReinterviewAsync();
        await controller.Network.InvokeAsync(() => { }).WaitAsync(TestTimeouts.Default);
        var outcomeWhileQueued = controller.Nodes[20].InterviewOutcome;
        simulator.RejectedRequestNodeInfo = 0;
        simulator.Time.Advance(TimeSpan.FromSeconds(5));
        var outcome = await reinterview.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(ZWaveInterviewOutcome.InProgress, outcomeWhileQueued);
        Assert.Equal(ZWaveInterviewOutcome.Complete, outcome);
        Assert.Equal(new[] { ZWaveInterviewOutcome.InProgress, ZWaveInterviewOutcome.Complete }, outcomes);
    }

    [Fact]
    public async Task WhenAReinterviewReplacesARunThatJustFailed_ThenTheResultOfThatRunDoesNotChangeTheOutcome()
    {
        // Arrange
        var logger = new GivingUpGate();
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20)) { RejectedRequestNodeInfo = 1 };
        await using var controller = await simulator.ConnectAsync(new ZWaveControllerOptions { InterviewAttempts = 1 }, new RecordingLoggerFactory(logger)).WaitAsync(TestTimeouts.Default);
        var outcomes = new ConcurrentQueue<ZWaveInterviewOutcome>();
        controller.InterviewOutcomeChanged += (_, args) => outcomes.Enqueue(args.Outcome);
        controller.StartInterview();
        await logger.Reached.WaitAsync(TestTimeouts.Default);

        // Act
        var reinterview = controller.Nodes[20].ReinterviewAsync();
        await controller.Network.InvokeAsync(() => { }).WaitAsync(TestTimeouts.Default);
        logger.Release();
        var outcome = await reinterview.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(ZWaveInterviewOutcome.Complete, outcome);
        Assert.Equal(new[] { ZWaveInterviewOutcome.InProgress, ZWaveInterviewOutcome.Complete }, outcomes);
    }

    [Fact]
    public async Task WhenADeadNodeIsReinterviewed_ThenTheReinterviewWaitsUntilTheNodeIsAliveAndCompletes()
    {
        // Arrange
        var node = SimulatedNodes.BinarySwitch(20);
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].State.IsDynamicRefreshDone);
        node.IsDead = true;
        Assert.False(await controller.Nodes[20].PingAsync().WaitAsync(TestTimeouts.Default));

        // Act
        var reinterview = controller.Nodes[20].ReinterviewAsync();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].State.InterviewProgress == InterviewProgress.Dead);
        var outcomeWhileDead = controller.Nodes[20].InterviewOutcome;
        var isCompleteWhileDead = reinterview.IsCompleted;
        node.IsDead = false;
        simulator.SendCommand(20, new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.Off });
        var outcome = await reinterview.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(ZWaveInterviewOutcome.WaitingForNode, outcomeWhileDead);
        Assert.False(isCompleteWhileDead);
        Assert.Equal(ZWaveInterviewOutcome.Complete, outcome);
        Assert.Equal(ZWaveInterviewStage.Complete, controller.Nodes[20].InterviewStage);
        Assert.Equal(2, simulator.Stick.ReceivedDataFrames.Count(frame => frame.Function == FunctionId.RequestNodeInfo));
    }

    [Fact]
    public async Task WhenTheReinterviewFailsUnexpectedly_ThenItsTaskCompletesWithGivenUp()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var controller = await simulator.ConnectAsync(InterviewRetries.DistinctTimeouts).WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].State.IsDynamicRefreshDone);

        // The first attempt fails, and the delay before the next one fails as no expected failure would.
        simulator.RejectedRequestNodeInfo = 1;
        simulator.Time.FailNextTimer(TimeSpan.FromSeconds(5), new InvalidOperationException("The timer could not be created."));

        // Act
        var outcome = await controller.Nodes[20].ReinterviewAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(ZWaveInterviewOutcome.GivenUp, outcome);
        Assert.Equal(ZWaveInterviewOutcome.GivenUp, controller.Nodes[20].InterviewOutcome);
    }

    [Fact]
    public async Task WhenANodeThatWakesUpManuallyOnlyIsReinterviewed_ThenItIsNotSentBackToSleepBeforeItsWakeUpIntervalIsReadAgain()
    {
        // Arrange
        const string NotSentToSleep = "Node 21 wakes up manually only, so it is not sent back to sleep.";
        var logger = new RecordingLogger();
        var node = SimulatedNodes.SleepingSensor(21);
        node.On<WakeUpIntervalGet>(_ => new WakeUpIntervalReport { Seconds = 0, NodeId = SimulatedController.OwnNodeId });
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync(loggerFactory: new RecordingLoggerFactory(logger)).WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        simulator.WakeUp(21);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[21].State.IsDynamicRefreshDone);
        var notSentToSleepBefore = logger.Entries.Count(entry => entry.Message == NotSentToSleep);

        // The first attempt of the reinterview fails at Manufacturer Specific, before the static part of Wake Up.
        var dropped = DroppedAnswer.Of<ManufacturerSpecificGet>(simulator, node, _ => new ManufacturerSpecificReport { ManufacturerId = 0x0086, ProductTypeId = 0x0002, ProductId = 0x0064 });

        // Act
        var reinterview = controller.Nodes[21].ReinterviewAsync();
        await dropped.AdvancePastReportTimeoutAsync(simulator);
        await simulator.Time.WaitForTimerAsync(TimeSpan.FromSeconds(5));
        await AsyncTestHelpers.WaitUntilAsync(() => logger.Entries.Count(entry => entry.Message == NotSentToSleep) > notSentToSleepBefore);
        simulator.Time.Advance(TimeSpan.FromSeconds(5));
        var outcome = await reinterview.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(ZWaveInterviewOutcome.Complete, outcome);
        Assert.True(controller.Nodes[21].State.HasManualWakeUpOnly(controller.Nodes[21].Endpoints[0].State));
        Assert.DoesNotContain(node.Received, item => item.Command is WakeUpNoMoreInformation);
        Assert.DoesNotContain(simulator.Time.Timers, timer => timer.DueTime == SendToSleepDelay);
    }

    [Fact]
    public async Task WhenAnEndpointIsMissingInAReinterviewThatIsReplacedBeforeItCompletes_ThenTheNextReinterviewKeepsItsObject()
    {
        // Arrange
        var simulatedNode = SimulatedNodes.MultiChannelSwitch(30);
        var simulator = new SimulatedController(simulatedNode);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[30].State.IsDynamicRefreshDone);
        var node = controller.Nodes[30];
        var endpoint2 = node.Endpoints[2];

        // The first reinterview finds only endpoint 1, then waits for the version of its Binary Switch, which the root does not have.
        var individualEndpoints = (byte)1;
        var answersSwitchVersion = false;
        simulatedNode
            .On<MultiChannelEndPointGet>(_ => new MultiChannelEndPointReport { Identical = false, Dynamic = false, IndividualEndPoints = Volatile.Read(ref individualEndpoints), AggregatedEndPoints = 0 })
            .On<VersionCommandClassGet>(get => get.RequestedCommandClass switch
            {
                ZWaveCommandClassId.SwitchBinary when !Volatile.Read(ref answersSwitchVersion) => null,
                ZWaveCommandClassId.MultiChannel => new VersionCommandClassReport { RequestedCommandClass = get.RequestedCommandClass, CommandClassVersion = 4 },
                _ => new VersionCommandClassReport { RequestedCommandClass = get.RequestedCommandClass, CommandClassVersion = 1 }
            });
        var replaced = node.ReinterviewAsync();
        await AsyncTestHelpers.WaitUntilAsync(() => node.Endpoints.Length == 2);

        // Act
        Volatile.Write(ref individualEndpoints, 2);
        Volatile.Write(ref answersSwitchVersion, true);
        var outcome = await node.ReinterviewAsync().WaitAsync(TestTimeouts.Default);
        await replaced.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(ZWaveInterviewOutcome.Complete, outcome);
        Assert.Equal(3, node.Endpoints.Length);
        Assert.Same(endpoint2, node.Endpoints[2]);
        Assert.Empty(node.State.RetiredEndpoints);
    }

    [Fact]
    public async Task WhenTheNodeIsNotActive_ThenReinterviewThrows()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20), SimulatedNodes.BinarySwitch(30));
        await using var controller = await simulator.ConnectAsync(new ZWaveControllerOptions { ActiveNodeIds = new HashSet<byte> { 30 } }).WaitAsync(TestTimeouts.Default);
        controller.StartInterview();

        // Act & Assert
        Assert.Throws<InvalidOperationException>(() => { _ = controller.Nodes[20].ReinterviewAsync(); });
        Assert.Throws<InvalidOperationException>(() => { _ = controller.Nodes[SimulatedController.OwnNodeId].ReinterviewAsync(); });
    }

    [Fact]
    public async Task WhenTheInterviewWasNotStarted_ThenReinterviewThrows()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act & Assert
        Assert.Throws<InvalidOperationException>(() => { _ = controller.Nodes[20].ReinterviewAsync(); });
    }

    [Fact]
    public async Task WhenTheControllerIsDisposed_ThenReinterviewThrows()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await controller.DisposeAsync().AsTask().WaitAsync(TestTimeouts.Default);

        // Act & Assert
        Assert.Throws<ObjectDisposedException>(() => { _ = controller.Nodes[20].ReinterviewAsync(); });
    }

    [Fact]
    public async Task WhenTheControllerIsDisposedWhileAReinterviewWaitsForTheWakeUp_ThenItsTaskFailsAndTheDisposalCompletes()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        await InterviewUntilAsleepAsync(simulator, controller, 21);
        var reinterview = controller.Nodes[21].ReinterviewAsync();

        // Act
        await controller.DisposeAsync().AsTask().WaitAsync(TestTimeouts.Default);

        // Assert
        await Assert.ThrowsAsync<ObjectDisposedException>(() => reinterview.WaitAsync(TestTimeouts.Default));
    }

    [Fact]
    public async Task WhenTheConnectionFailsWhileAReinterviewWaitsForTheWakeUp_ThenItsTaskFailsWithTheConnectionFailure()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        await InterviewUntilAsleepAsync(simulator, controller, 21);
        var reinterview = controller.Nodes[21].ReinterviewAsync();

        // Act
        simulator.Stick.FailReads(new IOException("Unplugged."));

        // Assert
        await Assert.ThrowsAsync<ZWaveConnectionException>(() => reinterview.WaitAsync(TestTimeouts.Default));
    }

    [Fact]
    public async Task WhenACommandIsSentToAnEndpointThatAReinterviewSetAside_ThenItThrowsBeforeAnythingIsQueuedUntilTheInterviewFindsTheEndpointAgain()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.MultiChannelSwitch(30));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[30].State.IsDynamicRefreshDone);
        var node = controller.Nodes[30];
        var endpoint = node.Endpoints[2];
        simulator.RejectedRequestNodeInfo = 1;
        var reinterview = node.ReinterviewAsync();
        await simulator.Time.WaitForTimerAsync(TimeSpan.FromSeconds(5));

        // Act
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => endpoint.SwitchBinary.SetAsync(true));
        simulator.Time.Advance(TimeSpan.FromSeconds(5));
        await reinterview.WaitAsync(TestTimeouts.Default);
        await endpoint.SwitchBinary.SetAsync(true).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Contains("not available", exception.Message);
        Assert.Single(simulator.Nodes[30].Received, item => item is { Endpoint: 2, Command: SwitchBinarySet });
    }

    [Fact]
    public async Task WhenAGetIsSentToAnEndpointThatAReinterviewSetAside_ThenItThrowsBeforeAnythingIsQueued()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.MultiChannelSwitch(30));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[30].State.IsDynamicRefreshDone);
        var node = controller.Nodes[30];
        var endpoint = node.Endpoints[2];
        simulator.RejectedRequestNodeInfo = 1;
        var reinterview = node.ReinterviewAsync();
        await simulator.Time.WaitForTimerAsync(TimeSpan.FromSeconds(5));
        var getsWhileWaiting = simulator.Nodes[30].Received.Count(item => item is { Endpoint: 2, Command: SwitchBinaryGet });

        // Act
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => endpoint.SwitchBinary.GetAsync());
        simulator.Time.Advance(TimeSpan.FromSeconds(5));
        await reinterview.WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => node.State.IsDynamicRefreshDone);
        var report = await endpoint.SwitchBinary.GetAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Contains("not available", exception.Message);
        Assert.False(report.IsOn);

        // Once by the values read after the reinterview, once by the Get after it; none while the endpoint was set aside.
        Assert.Equal(getsWhileWaiting + 2, simulator.Nodes[30].Received.Count(item => item is { Endpoint: 2, Command: SwitchBinaryGet }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenARequestToAnEndpointCrossesAReinterviewThatSetsItAside_ThenItThrowsBeforeAnythingIsQueued(bool isEmptied)
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.MultiChannelSwitch(30));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[30].State.IsDynamicRefreshDone);
        var node = controller.Nodes[30];
        var endpoint = node.Endpoints[2];

        // What a request sees that reads the state after the endpoint was emptied and the list after it was found again, or
        // that reads both after the endpoint was removed from the list and before it is emptied.
        await controller.Network.InvokeAsync(() =>
        {
            if (isEmptied)
            {
                endpoint.State = EndpointState.SetAside;
            }
            else
            {
                node.State = node.State with { Endpoints = [node.Endpoints[0]] };
            }
        }).WaitAsync(TestTimeouts.Default);

        // Act
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => endpoint.SwitchBinary.SetAsync(true));

        // Assert
        Assert.Contains("not available", exception.Message);
        Assert.DoesNotContain(simulator.Nodes[30].Received, item => item.Command is SwitchBinarySet);
    }

    [Fact]
    public async Task WhenAnEndpointIsNoLongerListedButNotEmptiedYet_ThenAnArgumentItsVersionCannotCarryThrowsInvalidOperationException()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.MultiChannelSwitch(30));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[30].State.IsDynamicRefreshDone);
        var node = controller.Nodes[30];
        var endpoint = node.Endpoints[2];
        await controller.Network.InvokeAsync(() =>
        {
            endpoint.State = EndpointState.Create(
            [
                new(ZWaveCommandClassId.Meter, new CommandClassState(2, IsSupported: true, IsControlled: false, IsInterviewed: true)),
                new(ZWaveCommandClassId.SensorMultilevel, new CommandClassState(4, IsSupported: true, IsControlled: false, IsInterviewed: true)),
                new(ZWaveCommandClassId.Notification, new CommandClassState(1, IsSupported: true, IsControlled: false, IsInterviewed: true))
            ]);
            node.State = node.State with { Endpoints = [node.Endpoints[0]] };
        }).WaitAsync(TestTimeouts.Default);

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() => endpoint.Meter.GetAsync(scale: 5));
        await Assert.ThrowsAsync<InvalidOperationException>(() => endpoint.SensorMultilevel.GetAsync(SensorMultilevelSensorType.Temperature));
        await Assert.ThrowsAsync<InvalidOperationException>(() => endpoint.Notification.GetAsync(NotificationType.Smoke));
    }

    [Fact]
    public async Task WhenACommandOfALaterVersionIsSentToTheRootDuringAReinterview_ThenItIsEncodedInTheLatestVersion()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].State.IsDynamicRefreshDone);
        var root = controller.Nodes[20].Endpoints[0];
        simulator.RejectedRequestNodeInfo = 1;
        var reinterview = controller.Nodes[20].ReinterviewAsync();
        await simulator.Time.WaitForTimerAsync(TimeSpan.FromSeconds(5));

        // Act
        await root.Meter.ResetAsync().WaitAsync(TestTimeouts.Default);
        await root.SwitchMultilevel.SetAsync(42, duration: 5).WaitAsync(TestTimeouts.Default);
        simulator.Time.Advance(TimeSpan.FromSeconds(5));
        await reinterview.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Single(simulator.Nodes[20].Received, item => item.Command is MeterReset);
        var set = Assert.IsType<SwitchMultilevelSet>(Assert.Single(simulator.Nodes[20].Received, item => item.Command is SwitchMultilevelSet).Command);
        Assert.Equal((byte)5, set.Duration);
    }

    [Fact]
    public async Task WhenACommandToAnEndpointWasQueuedBeforeAReinterviewSetTheEndpointAside_ThenItIsSentAsItWasEncoded()
    {
        // Arrange
        var simulatedNode = SimulatedNodes.MultiChannelSwitch(30);
        var simulator = new SimulatedController(simulatedNode);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[30].State.IsDynamicRefreshDone);
        var node = controller.Nodes[30];
        simulatedNode.On<SwitchBinaryGet>(_ => null, endpoint: 1);
        var getsBefore = simulatedNode.Received.Count(item => item is { Endpoint: 1, Command: SwitchBinaryGet });

        // The Get waits for its report, so the Set stays queued behind it.
        var get = node.Endpoints[1].SwitchBinary.GetAsync();
        await AsyncTestHelpers.WaitUntilAsync(() => simulatedNode.Received.Count(item => item is { Endpoint: 1, Command: SwitchBinaryGet }) == getsBefore + 1);
        var set = node.Endpoints[2].SwitchBinary.SetAsync(true);

        // Act
        var reinterview = node.ReinterviewAsync();
        await AsyncTestHelpers.WaitUntilAsync(() => node.Endpoints.Length == 1);
        simulator.SendCommand(30, new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.On }, endpoint: 1);
        var report = await get.WaitAsync(TestTimeouts.Default);
        await set.WaitAsync(TestTimeouts.Default);
        await reinterview.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.True(report.IsOn);
        Assert.Single(simulatedNode.Received, item => item is { Endpoint: 2, Command: SwitchBinarySet });
    }

    [Fact]
    public async Task WhenTheMultiChannelVersionOfTheRootIsNotKnown_ThenACommandToAnEndpointIsEncapsulatedInMultiChannel()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.MultiChannelSwitch(30));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[30].State.IsDynamicRefreshDone);
        var node = controller.Nodes[30];

        // What a request sees when it found its endpoint just before a reinterview discarded the root's command classes.
        await controller.Network.InvokeAsync(() => node.Endpoints[0].State = EndpointState.Empty).WaitAsync(TestTimeouts.Default);

        // Act
        await node.Endpoints[2].SwitchBinary.SetAsync(true).WaitAsync(TestTimeouts.Default);

        // Assert
        byte[] multiChannelSet = [30, 7, (byte)ZWaveCommandClassId.MultiChannel, MultiChannelCmdEncap.CommandId, 0, 2, (byte)ZWaveCommandClassId.SwitchBinary, SwitchBinarySet.CommandId, 0xFF];
        Assert.Single(simulator.Stick.ReceivedDataFrames, frame => frame.Function == FunctionId.SendData && frame.Payload.AsSpan().StartsWith(multiChannelSet));
    }

    private static async Task InterviewUntilAsleepAsync(SimulatedController simulator, ZWaveController controller, byte nodeId)
    {
        controller.StartInterview();
        simulator.WakeUp(nodeId);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[nodeId].State.IsDynamicRefreshDone);
        await simulator.Time.WaitForTimerAsync(SendToSleepDelay);
        simulator.Time.Advance(SendToSleepDelay);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[nodeId].Status == ZWaveNodeStatus.Asleep);
    }

    // Holds a run between its last failed attempt and its result, where its cancellation has no effect any more.
    private sealed class GivingUpGate : RecordingLogger, ILogger
    {
        private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Reached => _reached.Task;

        public void Release() => _released.TrySetResult();

        void ILogger.Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Log(logLevel, eventId, state, exception, formatter);
            if (formatter(state, exception).Contains("it is given up until the next connection", StringComparison.Ordinal))
            {
                _reached.TrySetResult();
                _released.Task.Wait(TestTimeouts.Default);
            }
        }
    }
}
