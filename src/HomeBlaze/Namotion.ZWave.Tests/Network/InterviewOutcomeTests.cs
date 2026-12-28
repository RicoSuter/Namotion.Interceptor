using System.Collections.Concurrent;
using Namotion.Interceptor.Testing;
using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.Network;
using Namotion.ZWave.Tests.Testing.Simulation;

namespace Namotion.ZWave.Tests.Network;

public class InterviewOutcomeTests
{
    [Fact]
    public async Task WhenTheControllerIsConnected_ThenEveryOtherNodeIsNotStartedAndTheOwnNodeIsComplete()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20), SimulatedNodes.SleepingSensor(21));

        // Act
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(ZWaveInterviewOutcome.NotStarted, controller.Nodes[20].InterviewOutcome);
        Assert.Equal(ZWaveInterviewOutcome.NotStarted, controller.Nodes[21].InterviewOutcome);
        Assert.Equal(ZWaveInterviewOutcome.Complete, controller.Nodes[SimulatedController.OwnNodeId].InterviewOutcome);
    }

    [Fact]
    public async Task WhenAListeningNodeIsInterviewed_ThenItsOutcomeIsInProgressAndThenComplete()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var changes = RecordOutcomes(controller, 20);

        // Act
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].InterviewOutcome == ZWaveInterviewOutcome.Complete);

        // Assert
        Assert.Equal(
            new[] { (ZWaveInterviewOutcome.NotStarted, ZWaveInterviewOutcome.InProgress), (ZWaveInterviewOutcome.InProgress, ZWaveInterviewOutcome.Complete) },
            changes);
        Assert.Equal(ZWaveInterviewStage.Complete, controller.Nodes[20].InterviewStage);
    }

    [Fact]
    public async Task WhenTheOutcomeBecomesComplete_ThenTheStageChangeToCompleteWasRaisedBefore()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var events = new ConcurrentQueue<string>();
        controller.InterviewStageChanged += (_, args) => { if (args.Stage == ZWaveInterviewStage.Complete) events.Enqueue("stage"); };
        controller.InterviewOutcomeChanged += (_, args) => { if (args.Outcome == ZWaveInterviewOutcome.Complete) events.Enqueue($"outcome {args.Node.InterviewOutcome}"); };

        // Act
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => events.Count == 2);

        // Assert
        Assert.Equal(new[] { "stage", "outcome Complete" }, events);
    }

    [Fact]
    public async Task WhenAnAttemptFailed_ThenTheOutcomeStaysInProgressDuringTheRetryDelay()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20)) { RejectedRequestNodeInfo = 1 };
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();

        // Act
        await simulator.Time.WaitForTimerAsync(TimeSpan.FromSeconds(5));

        // Assert
        Assert.Equal(ZWaveInterviewOutcome.InProgress, controller.Nodes[20].InterviewOutcome);
    }

    [Fact]
    public async Task WhenEveryAttemptFails_ThenTheOutcomeIsGivenUp()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20)) { RejectedRequestNodeInfo = int.MaxValue };
        await using var controller = await simulator.ConnectAsync(InterviewRetries.DistinctTimeouts).WaitAsync(TestTimeouts.Default);
        var changes = RecordOutcomes(controller, 20);
        controller.StartInterview();

        // Act
        await InterviewRetries.AdvanceThroughDelaysAsync(simulator);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].InterviewOutcome == ZWaveInterviewOutcome.GivenUp);

        // Assert
        Assert.Equal(
            new[] { (ZWaveInterviewOutcome.NotStarted, ZWaveInterviewOutcome.InProgress), (ZWaveInterviewOutcome.InProgress, ZWaveInterviewOutcome.GivenUp) },
            changes);
    }

    [Fact]
    public async Task WhenASleepingNodeIsAsleep_ThenItsOutcomeIsWaitingForNodeUntilItWakesUp()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var changes = RecordOutcomes(controller, 21);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[21].InterviewOutcome == ZWaveInterviewOutcome.WaitingForNode);

        // Act
        simulator.WakeUp(21);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[21].InterviewOutcome == ZWaveInterviewOutcome.Complete);

        // Assert
        Assert.Equal(
            new[]
            {
                (ZWaveInterviewOutcome.NotStarted, ZWaveInterviewOutcome.WaitingForNode),
                (ZWaveInterviewOutcome.WaitingForNode, ZWaveInterviewOutcome.InProgress),
                (ZWaveInterviewOutcome.InProgress, ZWaveInterviewOutcome.Complete)
            },
            changes);
    }

    [Fact]
    public async Task WhenADeadNodeIsAliveAgain_ThenItsOutcomeGoesFromWaitingForNodeToComplete()
    {
        // Arrange
        var node = SimulatedNodes.Dead(9);
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[9].InterviewOutcome == ZWaveInterviewOutcome.WaitingForNode);

        // Act
        node.IsDead = false;
        simulator.SendCommand(9, new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.Off });
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[9].InterviewOutcome == ZWaveInterviewOutcome.Complete);

        // Assert
        Assert.Equal(ZWaveInterviewStage.Complete, controller.Nodes[9].InterviewStage);
    }

    [Fact]
    public async Task WhenADeadNodeIsAliveAgain_ThenTheStatusChangeIsRaisedBeforeTheOutcomeChange()
    {
        // Arrange
        var node = SimulatedNodes.Dead(9);
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[9].State.InterviewProgress == InterviewProgress.Dead);
        var events = new ConcurrentQueue<string>();
        controller.NodeStatusChanged += (_, args) => events.Enqueue($"status {args.Status}");
        controller.InterviewOutcomeChanged += (_, args) => events.Enqueue($"outcome {args.Outcome}");

        // Act
        node.IsDead = false;
        simulator.SendCommand(9, new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.Off });
        await AsyncTestHelpers.WaitUntilAsync(() => events.Contains("outcome Complete"));

        // Assert
        Assert.Equal(new[] { "status Alive", "outcome InProgress", "outcome Complete" }, events);
    }

    [Fact]
    public async Task WhenTheNodeIsNotActive_ThenItsOutcomeStaysNotStarted()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20), SimulatedNodes.BinarySwitch(30));
        await using var controller = await simulator.ConnectAsync(new ZWaveControllerOptions { ActiveNodeIds = new HashSet<byte> { 30 } }).WaitAsync(TestTimeouts.Default);

        // Act
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[30].InterviewOutcome == ZWaveInterviewOutcome.Complete);

        // Assert
        Assert.Equal(ZWaveInterviewOutcome.NotStarted, controller.Nodes[20].InterviewOutcome);
    }

    private static ConcurrentQueue<(ZWaveInterviewOutcome Previous, ZWaveInterviewOutcome Outcome)> RecordOutcomes(ZWaveController controller, byte nodeId)
    {
        var changes = new ConcurrentQueue<(ZWaveInterviewOutcome, ZWaveInterviewOutcome)>();
        controller.InterviewOutcomeChanged += (_, args) =>
        {
            if (args.Node.Id == nodeId)
            {
                changes.Enqueue((args.PreviousOutcome, args.Outcome));
            }
        };

        return changes;
    }
}
