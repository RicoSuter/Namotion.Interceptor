using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Testing;
using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.Network;
using Namotion.ZWave.SerialApi;
using Namotion.ZWave.Tests.Testing.Simulation;

namespace Namotion.ZWave.Tests.Network;

/// <summary>What waits while an operation runs and while an added node is set up, and the node's SUC return route.</summary>
public class InterviewGateTests
{
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(59);

    [Fact]
    public async Task WhenAnOperationRuns_ThenNewInterviewAttemptsWaitButCommandsAndSupervisionAnswersDoNot()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20), SimulatedNodes.SleepingSensor(21));
        await using var controller = await ConnectAsync(simulator);
        var operation = await controller.StartRemoveNodeAsync(Window).WaitAsync(TestTimeouts.Default);

        // Act
        controller.StartInterview();
        simulator.WakeUp(21);
        simulator.SendCommand(20, new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.Off }, supervisionSessionId: 5);
        await controller.Nodes[20].Endpoints[0].SwitchBinary.SetAsync(true).WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => simulator.Nodes[20].Received.Any(item => item.Command is SupervisionReport));
        var requestsWhileItRuns = simulator.Stick.ReceivedDataFrames.Count(frame => frame.Function == FunctionId.RequestNodeInfo);
        var pingsWhileItRuns = simulator.Nodes[20].Received.Count(item => item.Command.CommandClass == ZWaveCommandClassId.NoOperation);
        var awakeCount = controller.Nodes[21].State.KeepAwakeCount;
        operation.RequestStop();
        await operation.Completion.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(0, requestsWhileItRuns);
        Assert.Equal(0, pingsWhileItRuns);
        Assert.Equal(0, awakeCount);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].InterviewOutcome == ZWaveInterviewOutcome.Complete);
    }

    [Fact]
    public async Task WhenAnOperationStartsDuringAnAttempt_ThenTheAttemptFinishesAndOnlyItsRefreshWaits()
    {
        // Arrange: the attempt is held at its identity, which the node answers once the operation runs.
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var dropped = DroppedAnswer.Of<ManufacturerSpecificGet>(simulator, simulator.Nodes[20], _ => new ManufacturerSpecificReport { ManufacturerId = 0x0086, ProductTypeId = 0x0001, ProductId = 0x005A });
        await using var controller = await simulator.ConnectAsync(SimulatedOperations.Enabled with { InterviewAttempts = 2 }).WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => simulator.Nodes[20].Received.Any(item => item.Command is ManufacturerSpecificGet));
        var operation = await controller.StartRemoveNodeAsync(Window).WaitAsync(TestTimeouts.Default);

        // Act: the first attempt fails while the operation runs, so the second one, which is the last, waits after its delay.
        await dropped.AdvancePastReportTimeoutAsync(simulator);
        // The connect started a timer with the same time for its STOPs.
        await simulator.PassAsync(TimeSpan.FromSeconds(5), occurrence: 2);
        await controller.Nodes[20].PingAsync().WaitAsync(TestTimeouts.Default);
        var readsWhileItRuns = simulator.Nodes[20].Received.Count(item => item.Command is ManufacturerSpecificGet);
        operation.RequestStop();
        await operation.Completion.WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].State.IsDynamicRefreshDone);

        // Assert
        Assert.Equal(1, readsWhileItRuns);
        Assert.Equal(ZWaveInterviewOutcome.Complete, controller.Nodes[20].InterviewOutcome);
        Assert.Equal(2, simulator.Nodes[20].Received.Count(item => item.Command is ManufacturerSpecificGet));
    }

    [Fact]
    public async Task WhenAnOperationStartsBeforeTheRefreshOfAnAttempt_ThenTheRefreshWaitsWithoutKeepingTheNodeAwake()
    {
        // Arrange: the operation starts in the event of the complete stage, before the values are read.
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        await using var controller = await ConnectAsync(simulator);
        var started = new TaskCompletionSource<Task<ZWaveNetworkOperation>>(TaskCreationOptions.RunContinuationsAsynchronously);
        controller.InterviewStageChanged += (_, args) =>
        {
            if (args.Stage == ZWaveInterviewStage.Complete)
            {
                started.SetResult(controller.StartRemoveNodeAsync(Window));
            }
        };
        controller.StartInterview();

        // Act
        simulator.WakeUp(21);
        var operation = await (await started.Task.WaitAsync(TestTimeouts.Default)).WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[21].State.KeepAwakeCount == 0);
        var readsWhileItRuns = simulator.Nodes[21].Received.Count(item => item.Command is BatteryGet);
        operation.RequestStop();
        await operation.Completion.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(0, readsWhileItRuns);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[21].State.IsDynamicRefreshDone);
        Assert.Single(simulator.Nodes[21].Received, item => item.Command is BatteryGet);
    }

    [Fact]
    public async Task WhenANodeIsReinterviewedWhileAnOperationRuns_ThenItsEndpointsCanBeUsedUntilTheInterviewStarts()
    {
        // Arrange: the run of an added node starts while it is requested, so its first work item would be queued then.
        var simulator = CreateSimulator(SimulatedNodes.MultiChannelSwitch(24));
        await using var controller = await ConnectAsync(simulator);
        controller.StartInterview();
        var add = await controller.StartAddNodeAsync(Window, onNodeIdAssigned: null).WaitAsync(TestTimeouts.Default);
        simulator.FinishAdd(24);
        await add.Completion.WaitAsync(TestTimeouts.Default);
        var node = controller.Nodes[24];
        await AsyncTestHelpers.WaitUntilAsync(() => node.InterviewOutcome == ZWaveInterviewOutcome.Complete && controller.Nodes[20].State.IsDynamicRefreshDone);
        var operation = await controller.StartRemoveNodeAsync(Window).WaitAsync(TestTimeouts.Default);

        // Act
        var reinterview = node.ReinterviewAsync();
        await controller.Network.InvokeAsync(static () => { }).WaitAsync(TestTimeouts.Default);
        var stageWhileItRuns = node.InterviewStage;
        var exception = await Record.ExceptionAsync(() => node.Endpoints[1].SwitchBinary.SetAsync(true).WaitAsync(TestTimeouts.Default));
        operation.RequestStop();
        await operation.Completion.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(ZWaveInterviewStage.Complete, stageWhileItRuns);
        Assert.Null(exception);
        Assert.Equal(ZWaveInterviewOutcome.Complete, await reinterview.WaitAsync(TestTimeouts.Default));
        Assert.Equal(2, simulator.Nodes[24].Received.Count(item => item.Command is ManufacturerSpecificGet));
        Assert.Equal(1, CountFrames(simulator, FunctionId.DeleteSucReturnRoute));
    }

    [Fact]
    public async Task WhenANodeIsAdded_ThenItsReturnRouteIsDeletedAndAssignedBeforeItsInterviewAndTheOthersWait()
    {
        // Arrange: the interview of node 20 starts only after the one of the added node.
        var simulator = CreateSimulator();
        await using var controller = await ConnectAsync(simulator);
        var operation = await controller.StartAddNodeAsync(Window, onNodeIdAssigned: null).WaitAsync(TestTimeouts.Default);
        controller.StartInterview();

        // Act
        simulator.FinishAdd(24);
        await operation.Completion.WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].InterviewOutcome == ZWaveInterviewOutcome.Complete);

        // Assert
        var requests = simulator.Stick.ReceivedDataFrames
            .Where(frame => frame.Function is FunctionId.DeleteSucReturnRoute or FunctionId.AssignSucReturnRoute or FunctionId.RequestNodeInfo)
            .Select(frame => (frame.Function, NodeId: frame.Payload[0]));
        Assert.Equal(
            [(FunctionId.DeleteSucReturnRoute, (byte)24), (FunctionId.AssignSucReturnRoute, (byte)24), (FunctionId.RequestNodeInfo, (byte)24), (FunctionId.RequestNodeInfo, (byte)20)],
            requests);
        var firstOf20 = simulator.Stick.ReceivedDataFrames.ToList().FindIndex(frame => frame.Function == FunctionId.SendData && frame.Payload[0] == 20);
        var lastVersionOf24 = simulator.Stick.ReceivedDataFrames.ToList().FindLastIndex(frame => frame.Function == FunctionId.SendData && frame.Payload[0] == 24 && frame.Payload[2] == (byte)ZWaveCommandClassId.Version);
        Assert.True(lastVersionOf24 < firstOf20);
    }

    [Fact]
    public async Task WhenTheAddedNodeFellAsleep_ThenTheOthersContinueAtOnceAndItsReturnRouteIsNotTriedAgain()
    {
        // Arrange
        var simulator = CreateSimulator(SimulatedNodes.SleepingSensor(24));
        simulator.Management.ReturnRouteStatus = 1;
        await using var controller = await ConnectAsync(simulator);
        var operation = await controller.StartAddNodeAsync(Window, onNodeIdAssigned: null).WaitAsync(TestTimeouts.Default);
        controller.StartInterview();

        // Act
        simulator.FinishAdd(24);
        await operation.Completion.WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].InterviewOutcome == ZWaveInterviewOutcome.Complete);
        simulator.WakeUp(24);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[24].InterviewOutcome == ZWaveInterviewOutcome.Complete);

        // Assert
        Assert.Equal(TimeSpan.Zero, simulator.Time.Elapsed);
        await AssertNoRetryAsync(simulator, 1);
    }

    [Fact]
    public async Task WhenTheInterviewOfTheAddedNodeTakesTooLong_ThenTheOthersContinueAfterTwoMinutes()
    {
        // Arrange: the route of the added node gets no callback, so its interview does not start.
        var simulator = CreateSimulator();
        simulator.Management.ReturnRouteStatus = null;
        var options = SimulatedOperations.Enabled with { CallbackTimeout = TimeSpan.FromMinutes(5) };
        await using var controller = await simulator.ConnectAsync(options).WaitAsync(TestTimeouts.Default);
        var operation = await controller.StartAddNodeAsync(Window, onNodeIdAssigned: null).WaitAsync(TestTimeouts.Default);
        simulator.FinishAdd(24);
        await operation.Completion.WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => CountFrames(simulator, FunctionId.DeleteSucReturnRoute) == 1);
        var isOpenBefore = controller.Network.Management.InterviewGate.IsOpenFor(controller.Nodes[20]);

        // Act
        await simulator.PassAsync(NetworkOperationLimits.InterviewPriority);

        // Assert
        Assert.False(isOpenBefore);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Network.Management.InterviewGate.IsOpenFor(controller.Nodes[20]));
    }

    [Fact]
    public async Task WhenANodeIsAdded_ThenItsInterviewCanStartAtOnceAndWaitsOnlyForTheNextOperation()
    {
        // Arrange: the handler runs in the work item that publishes the node, before the operation ends.
        var simulator = CreateSimulator();
        await using var controller = await ConnectAsync(simulator);
        var gate = controller.Network.Management.InterviewGate;
        (bool OfAdded, bool OfOther)? isOpenWhenPublished = null;
        controller.NodeAdded += (_, args) => isOpenWhenPublished = (gate.IsOpenFor(args.Node), gate.IsOpenFor(controller.Nodes[20]));
        var first = await controller.StartAddNodeAsync(Window, onNodeIdAssigned: null).WaitAsync(TestTimeouts.Default);
        simulator.FinishAdd(24);
        await first.Completion.WaitAsync(TestTimeouts.Default);

        // Act: the interview was not started, so the node keeps its priority.
        var second = await controller.StartAddNodeAsync(Window, onNodeIdAssigned: null).WaitAsync(TestTimeouts.Default);
        var isOpenDuringTheSecond = gate.IsOpenFor(controller.Nodes[24]);
        second.RequestStop();
        await second.Completion.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal((true, false), isOpenWhenPublished);
        Assert.False(isOpenDuringTheSecond);
        Assert.True(gate.IsOpenFor(controller.Nodes[24]));
        Assert.False(gate.IsOpenFor(controller.Nodes[20]));
    }

    [Theory]
    [InlineData(ZWaveInterviewOutcome.InProgress, false)]
    [InlineData(ZWaveInterviewOutcome.Complete, true)]
    [InlineData(ZWaveInterviewOutcome.WaitingForNode, true)]
    [InlineData(ZWaveInterviewOutcome.GivenUp, true)]
    public async Task WhenTheInterviewOfTheAddedNodeHasAnOutcome_ThenTheOthersContinueUnlessItGoesOn(ZWaveInterviewOutcome outcome, bool isOpen)
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20), SimulatedNodes.BinarySwitch(24));
        await using var controller = await ConnectAsync(simulator);
        var gate = controller.Network.Management.InterviewGate;
        gate.BeginPriority(controller.Nodes[24]);

        // Act
        gate.OnInterviewOutcomeChanged(controller.Nodes[24], outcome);

        // Assert
        Assert.Equal(isOpen, gate.IsOpenFor(controller.Nodes[20]));
    }

    [Fact]
    public async Task WhenTheInterviewOrTheLimitOfAnOlderAddedNodeEnds_ThenTheNewerOneKeepsItsPriority()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20), SimulatedNodes.BinarySwitch(24), SimulatedNodes.BinarySwitch(25));
        await using var controller = await ConnectAsync(simulator);
        var gate = controller.Network.Management.InterviewGate;
        var half = NetworkOperationLimits.InterviewPriority / 2;
        gate.BeginPriority(controller.Nodes[24]);
        simulator.Time.Advance(half);
        gate.BeginPriority(controller.Nodes[25]);

        // Act
        gate.OnInterviewOutcomeChanged(controller.Nodes[24], ZWaveInterviewOutcome.Complete);
        var isOpenAfterTheInterview = gate.IsOpenFor(controller.Nodes[20]);
        simulator.Time.Advance(half);
        var isOpenAfterTheLimit = gate.IsOpenFor(controller.Nodes[20]);
        simulator.Time.Advance(half);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => gate.IsOpenFor(controller.Nodes[20]));
        Assert.False(isOpenAfterTheInterview);
        Assert.False(isOpenAfterTheLimit);
    }

    [Theory]
    [InlineData("refused", "the controller refused it")]
    [InlineData("failed", "status 1")]
    public async Task WhenAReturnRouteFails_ThenBothAreTriedOnceMoreAfterTheInterviewWithWarnings(string failure, string reason)
    {
        // Arrange
        var logger = new RecordingLogger();
        var simulator = CreateSimulator();
        simulator.Management.ReturnRouteResponse = failure == "refused" ? (byte)0 : (byte)1;
        simulator.Management.ReturnRouteStatus = 1;
        simulator.Management.SwapsReturnRouteFunctions = true;
        await using var controller = await simulator.ConnectAsync(SimulatedOperations.Enabled, new RecordingLoggerFactory(logger)).WaitAsync(TestTimeouts.Default);
        controller.StartInterview();

        // Act
        var operation = await controller.StartAddNodeAsync(Window, onNodeIdAssigned: null).WaitAsync(TestTimeouts.Default);
        simulator.FinishAdd(24);
        await operation.Completion.WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[24].InterviewOutcome == ZWaveInterviewOutcome.Complete && logger.Warnings.Count() == 4);
        await controller.Nodes[24].ReinterviewAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        string[] warnings =
        [
            $"Function 0x55 for the SUC return route of node 24 failed: {reason}.",
            $"Function 0x51 for the SUC return route of node 24 failed: {reason}."
        ];
        Assert.Equal([.. warnings, .. warnings], logger.Warnings);
        Assert.Equal(
            [FunctionId.DeleteSucReturnRoute, FunctionId.AssignSucReturnRoute, FunctionId.RequestNodeInfo, FunctionId.DeleteSucReturnRoute, FunctionId.AssignSucReturnRoute, FunctionId.RequestNodeInfo],
            GetSetupFunctions(simulator));
        await AssertNoRetryAsync(simulator, 2);
    }

    [Theory]
    [InlineData("only the deletion fails")]
    [InlineData("frequently listening")]
    public async Task WhenTheReturnRouteIsAssignedOrTheNodeIsNotAlwaysListening_ThenItIsNotTriedAgain(string reason)
    {
        // Arrange
        var isFrequentListening = reason == "frequently listening";
        var added = SimulatedNodes.BinarySwitch(24, isFrequentListening ? SimulatedNodes.FrequentListeningSwitchProtocolInfo : null);
        added.IsAwake = isFrequentListening;
        var simulator = CreateSimulator(added);
        simulator.Stick.AcknowledgementHandler = request =>
        {
            simulator.Management.ReturnRouteStatus = isFrequentListening || request.Function == FunctionId.DeleteSucReturnRoute ? (byte)1 : (byte)0;
            return null;
        };
        await using var controller = await ConnectAsync(simulator);
        controller.StartInterview();

        // Act
        await AddAsync(controller, simulator);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[24].InterviewOutcome == ZWaveInterviewOutcome.Complete);

        // Assert
        Assert.Equal(isFrequentListening, controller.Nodes[24].ProtocolInfo.IsFrequentListening);
        await AssertNoRetryAsync(simulator, 1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenAnOperationStartsAsTheInterviewEnds_ThenTheReturnRouteIsTriedAgainOnlyAfterIt(bool isReinterviewed)
    {
        // Arrange: the report answers the read of the current values, the last step, which no longer waits for the gate. Its
        // end is a later work item than this handler. The interview starts after the add ended, so that the handler can
        // start an operation.
        var simulator = CreateSimulator();
        simulator.Management.ReturnRouteStatus = 1;
        await using var controller = await ConnectAsync(simulator);
        var started = new TaskCompletionSource<Task<ZWaveNetworkOperation>>(TaskCreationOptions.RunContinuationsAsynchronously);
        controller.CommandReceived += (_, args) =>
        {
            if (args.Node.Id == 24 && args.Received.Command is SwitchBinaryReport && !started.Task.IsCompleted)
            {
                started.SetResult(controller.StartRemoveNodeAsync(Window));
            }
        };

        // Act
        await AddAsync(controller, simulator);
        controller.StartInterview();
        var operation = await (await started.Task.WaitAsync(TestTimeouts.Default)).WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[24].State.InterviewProgress == InterviewProgress.Complete);
        await AssertNoRetryAsync(simulator, 1);
        Task reinterview = isReinterviewed ? controller.Nodes[24].ReinterviewAsync() : Task.CompletedTask;
        operation.RequestStop();
        await operation.Completion.WaitAsync(TestTimeouts.Default);
        await reinterview.WaitAsync(TestTimeouts.Default);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => CountFrames(simulator, FunctionId.AssignSucReturnRoute) == 2);
        await AssertNoRetryAsync(simulator, 2);
    }

    [Theory]
    [InlineData(FunctionId.DeleteSucReturnRoute, 1)]
    [InlineData(FunctionId.AssignSucReturnRoute, 2)]
    public async Task WhenAReinterviewReplacesTheFirstTryOfTheReturnRoute_ThenItIsTriedAgainAfterTheReinterview(byte pending, int expectedAssignments)
    {
        // Arrange: the pending request of the first try waits for its callback.
        var simulator = CreateSimulator();
        simulator.Stick.AcknowledgementHandler = request =>
        {
            simulator.Management.ReturnRouteStatus = request.Function == pending ? null : 1;
            return null;
        };
        await using var controller = await ConnectAsync(simulator);
        controller.StartInterview();
        await AddAsync(controller, simulator);
        await AsyncTestHelpers.WaitUntilAsync(() => CountFrames(simulator, pending) == 1);
        var request = simulator.Stick.ReceivedDataFrames.Single(frame => frame.Function == pending);
        simulator.Stick.AcknowledgementHandler = null;
        simulator.Management.ReturnRouteStatus = 0;

        // Act
        var reinterview = controller.Nodes[24].ReinterviewAsync();
        simulator.Stick.SendFrame(FrameType.Request, pending, request.Payload[1], 1);
        await reinterview.WaitAsync(TestTimeouts.Default);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => CountFrames(simulator, FunctionId.AssignSucReturnRoute) == expectedAssignments);
        Assert.Equal(2, CountFrames(simulator, FunctionId.DeleteSucReturnRoute));
    }

    [Fact]
    public async Task WhenAReinterviewReplacesTheQueuedSecondTryOfTheReturnRoute_ThenItIsTriedAfterTheReinterview()
    {
        // Arrange: the report answers the read of the current values, the last step. From then on, the line is busy, so that
        // the second try is queued behind the command.
        var simulator = CreateSimulator();
        simulator.Management.ReturnRouteStatus = 1;
        var busy = new BusyLine(simulator);
        await using var controller = await ConnectAsync(simulator);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].State.IsDynamicRefreshDone);
        var isBusy = false;
        var command = Task.CompletedTask;
        controller.CommandReceived += (_, args) =>
        {
            if (args.Node.Id == 24 && args.Received.Command is SwitchBinaryReport && !isBusy)
            {
                isBusy = true;
                command = busy.Block(controller, 20);
            }
        };
        await AddAsync(controller, simulator);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[24].State.InterviewProgress == InterviewProgress.Complete);
        await AssertNoRetryAsync(simulator, 1);

        // Act
        var reinterview = controller.Nodes[24].ReinterviewAsync();
        busy.Release();
        await command.WaitAsync(TestTimeouts.Default);
        await reinterview.WaitAsync(TestTimeouts.Default);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => CountFrames(simulator, FunctionId.AssignSucReturnRoute) == 2);
        await AssertNoRetryAsync(simulator, 2);
    }

    [Fact]
    public async Task WhenTheAddedNodeIsDeadBeforeItsInterviewIsComplete_ThenTheReturnRouteIsTriedAgainAfterALaterInterview()
    {
        // Arrange
        var added = SimulatedNodes.BinarySwitch(24);
        added.IsDead = true;
        var simulator = CreateSimulator(added);
        simulator.Management.ReturnRouteStatus = 1;
        await using var controller = await ConnectAsync(simulator);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].State.IsDynamicRefreshDone);
        var retryDelay = TimeSpan.FromSeconds(5);
        var timers = simulator.Time.Timers.Count(timer => timer.DueTime == retryDelay);
        await AddAsync(controller, simulator);
        var node = controller.Nodes[24];

        // An added node is alive at first, so the first attempt fails without a ping. Only the ping makes the node dead,
        // and the second attempt ends because of that.
        await simulator.Time.WaitForTimerAsync(retryDelay, timers + 1);
        var isAlive = await node.PingAsync().WaitAsync(TestTimeouts.Default);
        simulator.Time.Advance(retryDelay);
        await AsyncTestHelpers.WaitUntilAsync(() => node.State.InterviewProgress == InterviewProgress.Dead);
        var assignmentsBefore = CountFrames(simulator, FunctionId.AssignSucReturnRoute);

        // Act
        added.IsDead = false;
        simulator.SendCommand(24, new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.Off });
        await AsyncTestHelpers.WaitUntilAsync(() => node.InterviewOutcome == ZWaveInterviewOutcome.Complete);

        // Assert
        Assert.False(isAlive);
        Assert.Equal(1, assignmentsBefore);
        await AsyncTestHelpers.WaitUntilAsync(() => CountFrames(simulator, FunctionId.AssignSucReturnRoute) == 2);
    }

    [Fact]
    public async Task WhenTheCallbacksOfTheReturnRouteAreMissing_ThenEachTimesOutAndTheInterviewGoesOn()
    {
        // Arrange: a callback timeout that differs from the other limits.
        var simulator = CreateSimulator();
        simulator.Management.ReturnRouteStatus = null;
        var callbackTimeout = TimeSpan.FromSeconds(40);
        await using var controller = await simulator.ConnectAsync(SimulatedOperations.Enabled with { CallbackTimeout = callbackTimeout }).WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].State.IsDynamicRefreshDone);
        var timers = simulator.Time.Timers.Count(timer => timer.DueTime == callbackTimeout);

        // Act
        var operation = await controller.StartAddNodeAsync(Window, onNodeIdAssigned: null).WaitAsync(TestTimeouts.Default);
        simulator.FinishAdd(24);
        await operation.Completion.WaitAsync(TestTimeouts.Default);
        await simulator.PassAsync(callbackTimeout, timers + 1);
        await simulator.PassAsync(callbackTimeout, timers + 2);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[24].InterviewOutcome == ZWaveInterviewOutcome.Complete);

        // The second try waits for the callback of its deletion.
        await AsyncTestHelpers.WaitUntilAsync(() => CountFrames(simulator, FunctionId.DeleteSucReturnRoute) == 2);
        Assert.Equal(1, CountFrames(simulator, FunctionId.AssignSucReturnRoute));
    }

    [Fact]
    public async Task WhenTheControllerIsNotTheSuc_ThenNoReturnRouteIsSet()
    {
        // Arrange
        var logger = new RecordingLogger();
        var simulator = CreateSimulator();
        simulator.Stick.SetResponse(FunctionId.GetControllerCapabilities, 0x08);
        await using var controller = await simulator.ConnectAsync(SimulatedOperations.Enabled, new RecordingLoggerFactory(logger)).WaitAsync(TestTimeouts.Default);
        controller.StartInterview();

        // Act
        var operation = await controller.StartAddNodeAsync(Window, onNodeIdAssigned: null).WaitAsync(TestTimeouts.Default);
        simulator.FinishAdd(24);
        await operation.Completion.WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[24].InterviewOutcome == ZWaveInterviewOutcome.Complete);

        // Assert
        Assert.Equal(0, CountFrames(simulator, FunctionId.DeleteSucReturnRoute) + CountFrames(simulator, FunctionId.AssignSucReturnRoute));
        Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Debug && entry.Message.StartsWith("Node 24 gets no SUC return route", StringComparison.Ordinal));
    }

    private static async Task AddAsync(ZWaveController controller, SimulatedController simulator)
    {
        var operation = await controller.StartAddNodeAsync(Window, onNodeIdAssigned: null).WaitAsync(TestTimeouts.Default);
        simulator.FinishAdd(24);
        await operation.Completion.WaitAsync(TestTimeouts.Default);
    }

    private static async Task AssertNoRetryAsync(SimulatedController simulator, int tries)
    {
        await Assert.ThrowsAnyAsync<Exception>(() => AsyncTestHelpers.WaitUntilAsync(() => CountFrames(simulator, FunctionId.DeleteSucReturnRoute) > tries, TimeSpan.FromMilliseconds(200)));
        Assert.Equal((tries, tries), (CountFrames(simulator, FunctionId.DeleteSucReturnRoute), CountFrames(simulator, FunctionId.AssignSucReturnRoute)));
    }

    private static IEnumerable<byte> GetSetupFunctions(SimulatedController simulator) =>
        simulator.Stick.ReceivedDataFrames
            .Where(frame => frame.Function is FunctionId.DeleteSucReturnRoute or FunctionId.AssignSucReturnRoute or FunctionId.RequestNodeInfo && frame.Payload[0] == 24)
            .Select(frame => frame.Function);

    private static SimulatedController CreateSimulator(SimulatedNode? added = null)
    {
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20), added ?? SimulatedNodes.BinarySwitch(24));
        simulator.SetNetworkNodes(20);
        return simulator;
    }

    private static Task<ZWaveController> ConnectAsync(SimulatedController simulator) =>
        simulator.ConnectAsync(SimulatedOperations.Enabled).WaitAsync(TestTimeouts.Default);

    private static int CountFrames(SimulatedController simulator, byte function) =>
        simulator.Stick.ReceivedDataFrames.Count(frame => frame.Function == function);
}
