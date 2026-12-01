using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Testing;
using Namotion.ZWave.Network;
using Namotion.ZWave.SerialApi;
using Namotion.ZWave.Tests.Testing;
using Namotion.ZWave.Tests.Testing.Simulation;

namespace Namotion.ZWave.Tests.Network;

/// <summary>Removing a node, and everything it shares with adding one: the start, the window, the STOPs and the cleanup.</summary>
public class RemoveNodeTests
{
    private const byte Function = FunctionId.RemoveNodeFromNetwork;
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(59);

    // A response timeout that differs from the limit of LEARN_READY, so that a wait for the timer of the limit finds it.
    private static readonly ZWaveControllerOptions ReadyOptions = SimulatedOperations.Enabled with { ResponseTimeout = TimeSpan.FromSeconds(9) };

    [Fact]
    public async Task WhenANodeIsRemoved_ThenItIsRemovedButStaysInNodes()
    {
        // Arrange
        var simulator = CreateSimulator();
        await using var controller = await ConnectAsync(simulator);
        var node = controller.Nodes[20];
        var states = new ConcurrentQueue<ZWaveNetworkManagementState>();
        controller.NetworkManagementStateChanged += (_, _) => states.Enqueue(controller.NetworkManagementState);

        // Act
        var operation = await controller.StartRemoveNodeAsync(Window).WaitAsync(TestTimeouts.Default);
        var stepAfterStart = operation.Step;
        var deadline = operation.Deadline;
        var stateAfterStart = controller.NetworkManagementState;
        simulator.Management.SendProgress(SimulatedNetworkManagement.NodeFound);
        await operation.WaitForStepAsync(ZWaveNetworkOperationStep.DeviceFound);
        var deadlineAfterFound = operation.Deadline;
        simulator.Management.SendNodeId(20);
        await operation.WaitForStepAsync(ZWaveNetworkOperationStep.Finishing);
        simulator.RemoveNetworkNode(20);
        simulator.Management.SendProgress(SimulatedNetworkManagement.Done);
        var result = await operation.Completion.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(new ZWaveNetworkOperationResult(ZWaveNetworkOperationOutcome.Removed, 20, false, true), result);
        Assert.Equal(ZWaveNetworkOperationKind.RemoveNode, operation.Kind);
        Assert.Equal((byte)20, operation.NodeId);
        Assert.Equal(ZWaveNetworkOperationStep.WaitingForDevice, stepAfterStart);
        Assert.Equal(simulator.Time.GetUtcNow() + Window, deadline);
        Assert.Null(deadlineAfterFound);
        Assert.Equal(ZWaveNetworkOperationStep.Completed, operation.Step);
        Assert.Equal(ZWaveNetworkManagementState.Running, stateAfterStart);
        Assert.Equal(ZWaveNetworkManagementState.Ready, controller.NetworkManagementState);
        Assert.Same(node, controller.Nodes[20]);
        Assert.Equal(SimulatedControllerMode.Idle, simulator.Management.Mode);
        Assert.Equal(1, simulator.CountStarts(Function));
        Assert.Equal(new byte[] { 0 }, simulator.GetStops(Function));
        await AsyncTestHelpers.WaitUntilAsync(() => states.Contains(ZWaveNetworkManagementState.Ready));
    }

    [Theory]
    [InlineData(20, new byte[] { 20, 21 }, ZWaveNetworkOperationOutcome.ForeignDeviceReset)]
    [InlineData(0, new byte[] { 20, 21 }, ZWaveNetworkOperationOutcome.ForeignDeviceReset)]
    [InlineData(99, new byte[] { 20, 21 }, ZWaveNetworkOperationOutcome.ForeignDeviceReset)]
    [InlineData(20, new byte[] { 21 }, ZWaveNetworkOperationOutcome.Removed)]
    [InlineData(20, new byte[] { 20 }, ZWaveNetworkOperationOutcome.Unclear)]
    [InlineData(0, new byte[] { 21 }, ZWaveNetworkOperationOutcome.Unclear)]
    [InlineData(20, new byte[0], ZWaveNetworkOperationOutcome.Unclear)]
    [InlineData(20, new byte[] { 21, 24 }, ZWaveNetworkOperationOutcome.Unclear)]
    public async Task WhenTheControllerFinished_ThenTheNodeListDecidesTheOutcome(byte reportedId, byte[] nodeIdsAfter, ZWaveNetworkOperationOutcome expectedOutcome)
    {
        // Arrange
        var simulator = CreateSimulator();
        await using var controller = await ConnectAsync(simulator);
        var operation = await StartAndReportAsync(controller, simulator, reportedId);

        // Act
        simulator.SetNetworkNodes(nodeIdsAfter);
        simulator.Management.SendProgress(SimulatedNetworkManagement.Done);
        var result = await operation.Completion.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(expectedOutcome, result.Outcome);
        Assert.Equal(reportedId == 20 ? reportedId : null, result.NodeId);
        Assert.Equal(ZWaveNetworkManagementState.Ready, controller.NetworkManagementState);
    }

    [Theory]
    [InlineData(20, new byte[] { 21, 25 }, ZWaveNetworkOperationOutcome.Removed)]
    [InlineData(25, new byte[] { 20, 21 }, ZWaveNetworkOperationOutcome.Removed)]
    [InlineData(25, new byte[] { 20, 21, 25 }, ZWaveNetworkOperationOutcome.ForeignDeviceReset)]
    [InlineData(20, new byte[] { 21 }, ZWaveNetworkOperationOutcome.Unclear)]
    public async Task WhenTheControllerListsANodeWithoutProtocolInfo_ThenItCountsForTheOutcome(byte reportedId, byte[] nodeIdsAfter, ZWaveNetworkOperationOutcome expectedOutcome)
    {
        // Arrange
        var simulator = CreateSimulator();
        simulator.AddNetworkNode(25);
        await using var controller = await ConnectAsync(simulator);
        var operation = await StartAndReportAsync(controller, simulator, reportedId);

        // Act
        simulator.SetNetworkNodes(nodeIdsAfter);
        simulator.Management.SendProgress(SimulatedNetworkManagement.Done);
        var result = await operation.Completion.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(new ZWaveNetworkOperationResult(expectedOutcome, reportedId, false, true), result);
    }

    [Fact]
    public async Task WhenTheControllerReportsItsOwnIdAndNoLongerListsIt_ThenTheOutcomeIsUnclear()
    {
        // Arrange
        var simulator = CreateSimulator();
        await using var controller = await ConnectAsync(simulator);
        var operation = await StartAndReportAsync(controller, simulator, SimulatedController.OwnNodeId);

        // Act
        simulator.RemoveNetworkNode(SimulatedController.OwnNodeId);
        simulator.Management.SendProgress(SimulatedNetworkManagement.Done);

        // Assert
        Assert.Equal(ZWaveNetworkOperationOutcome.Unclear, (await operation.Completion.WaitAsync(TestTimeouts.Default)).Outcome);
    }

    [Fact]
    public async Task WhenTheNodeListAfterwardsCannotBeRead_ThenTheOutcomeIsUnclear()
    {
        // Arrange
        var simulator = CreateSimulator();
        await using var controller = await ConnectAsync(simulator);
        var operation = await StartAndReportAsync(controller, simulator, 20);

        // Act
        simulator.RemoveNetworkNode(20);
        simulator.InvalidNodeLists = 1;
        simulator.Management.SendProgress(SimulatedNetworkManagement.Done);
        var result = await operation.Completion.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(new ZWaveNetworkOperationResult(ZWaveNetworkOperationOutcome.Unclear, 20, false, true), result);
        Assert.Equal(ZWaveNetworkManagementState.Ready, controller.NetworkManagementState);
    }

    [Fact]
    public async Task WhenAnOperationCannotStart_ThenItThrowsWithoutAnyFrame()
    {
        // Arrange
        var simulator = CreateSimulator();
        await using var controller = await ConnectAsync(simulator);
        await using var unavailable = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var frames = simulator.Stick.ReceivedDataFrames.Count;

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() => unavailable.StartRemoveNodeAsync(Window));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => unavailable.StartRemoveNodeAsync(TimeSpan.Zero));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => unavailable.StartRemoveNodeAsync(ZWaveNetworkOperation.MaximumWindow + TimeSpan.FromTicks(1)));
        Assert.Equal(frames, simulator.Stick.ReceivedDataFrames.Count);
    }

    [Fact]
    public async Task WhenTwoOperationsStartAtTheSameTime_ThenOnlyOneRuns()
    {
        // Arrange
        var simulator = CreateSimulator();
        await using var controller = await ConnectAsync(simulator);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        // Act
        var starts = Enumerable.Range(0, 2).Select(_ => DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() =>
        {
            gate.Task.Wait(TestTimeouts.Default);
            return (Task)controller.StartRemoveNodeAsync(Window);
        })).ToArray();
        gate.SetResult();
        var exceptions = new List<Exception?>();
        foreach (var start in starts)
        {
            exceptions.Add(await Record.ExceptionAsync(() => start.WaitAsync(TestTimeouts.Default)));
        }

        // Assert
        Assert.Single(exceptions, exception => exception is null);
        Assert.Single(exceptions, exception => exception is InvalidOperationException);
        Assert.Equal(1, simulator.CountStarts(Function));
    }

    [Fact]
    public async Task WhenTheNodeListBeforeCannotBeRead_ThenNothingIsStarted()
    {
        // Arrange
        var simulator = CreateSimulator();
        await using var controller = await ConnectAsync(simulator);
        simulator.InvalidNodeLists = 1;

        // Act
        await Assert.ThrowsAsync<ZWaveException>(() => controller.StartRemoveNodeAsync(Window).WaitAsync(TestTimeouts.Default));

        // Assert
        Assert.Equal(ZWaveNetworkManagementState.Ready, controller.NetworkManagementState);
        Assert.Equal(0, simulator.CountStarts(Function));
        Assert.Empty(simulator.GetStops(Function));
    }

    [Theory]
    [InlineData(FunctionId.AddNodeToNetwork, new byte[] { 20 })]
    [InlineData(FunctionId.AddNodeToNetwork, new byte[] { 20, 21, 24 })]
    [InlineData(FunctionId.RemoveNodeFromNetwork, new byte[] { 20, 24 })]
    [InlineData(FunctionId.RemoveFailedNode, new byte[] { 20 })]
    public async Task WhenTheNodeListDiffersFromTheKnownOne_ThenTheStartThrowsAndOnlyReadsTheList(byte function, byte[] nodeIds)
    {
        // Arrange
        var simulator = CreateSimulator();
        await using var controller = await ConnectAsync(simulator);
        var frames = simulator.Stick.ReceivedDataFrames.Count;
        simulator.SetNetworkNodes(nodeIds);

        // Act
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => (function switch
        {
            FunctionId.AddNodeToNetwork => controller.StartAddNodeAsync(Window, onNodeIdAssigned: null),
            FunctionId.RemoveNodeFromNetwork => controller.StartRemoveNodeAsync(Window),
            _ => controller.StartRemoveFailedNodeAsync(21)
        }).WaitAsync(TestTimeouts.Default));

        // Assert
        Assert.Equal("The node list differs from the one this connection knows. Reconnect first.", exception.Message);
        Assert.Equal(FunctionId.GetSerialApiInitData, Assert.Single(simulator.Stick.ReceivedDataFrames.Skip(frames)).Function);
        Assert.Equal(ZWaveNetworkManagementState.Ready, controller.NetworkManagementState);
    }

    [Fact]
    public async Task WhenTheAckOfTheStartIsLost_ThenTheStartFailsWithTheOperationAndTheControllerIsStopped()
    {
        // Arrange
        var simulator = CreateSimulator();
        simulator.Management.ReportsReady = false;
        await using var controller = await ConnectAsync(simulator);
        var passLostAck = simulator.LoseAckOfStart(Function);

        // Act
        var start = controller.StartRemoveNodeAsync(Window);
        await passLostAck();
        await simulator.PassRetransmissionsAsync();
        var exception = await Assert.ThrowsAsync<ZWaveNetworkOperationException>(() => start.WaitAsync(TestTimeouts.Default));

        // The STOP waits for the missing ACK, which comes only now.
        simulator.Stick.SendToHost(FrameHeader.Ack);
        var result = await exception.Operation.Completion.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.IsType<ZWaveControllerException>(exception.InnerException);
        Assert.Equal(ZWaveNetworkOperationOutcome.Unclear, result.Outcome);
        Assert.True(result.IsStopConfirmed);
        Assert.Equal(SimulatedControllerMode.Idle, simulator.Management.Mode);
        Assert.Equal(new byte[] { 0 }, simulator.GetStops(Function));
    }

    [Fact]
    public async Task WhenTheControllerReportsReadyAlthoughItsAckIsLost_ThenTheStartSucceedsAndALaterFailureChangesNothing()
    {
        // Arrange
        var simulator = CreateSimulator();
        await using var controller = await ConnectAsync(simulator);
        var passLostAck = simulator.LoseAckOfStart(Function);

        // Act: the start returns before the ACK of its only write timed out, and the ping is sent afterwards.
        var operation = await controller.StartRemoveNodeAsync(Window).WaitAsync(TestTimeouts.Default);
        await passLostAck();
        var isAcknowledged = await controller.Nodes[21].PingAsync().WaitAsync(TestTimeouts.Default);
        simulator.Management.SendProgress(SimulatedNetworkManagement.NodeFound);
        await operation.WaitForStepAsync(ZWaveNetworkOperationStep.DeviceFound);

        // Assert
        Assert.True(isAcknowledged);
        Assert.Equal(1, simulator.CountStarts(Function));

        // The STOP of the disposal waits for the missing ACK, and the time does not pass any more.
        simulator.Stick.SendToHost(FrameHeader.Ack);
    }

    [Theory]
    [InlineData(FunctionId.AddNodeToNetwork)]
    [InlineData(FunctionId.RemoveNodeFromNetwork)]
    public async Task WhenTheControllerIsNotReadyWithinTenSeconds_ThenTheStartFailsAndTheControllerIsStopped(byte function)
    {
        // Arrange
        var simulator = CreateSimulator();
        simulator.Management.ReportsReady = false;
        await using var controller = await simulator.ConnectAsync(ReadyOptions).WaitAsync(TestTimeouts.Default);

        // Act
        var start = StartAsync(controller, function, Window);
        await simulator.PassAsync(TimeSpan.FromSeconds(10));
        var exception = await Assert.ThrowsAsync<ZWaveNetworkOperationException>(() => start.WaitAsync(TestTimeouts.Default));
        var result = await exception.Operation.Completion.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(ZWaveNetworkOperationOutcome.Unclear, result.Outcome);
        Assert.Equal(SimulatedControllerMode.Idle, simulator.Management.Mode);
        Assert.Equal(new byte[] { 0 }, simulator.GetStops(function));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenTheStartIsCanceledBeforeItIsWritten_ThenItIsNeverWritten(bool isListRead)
    {
        // Arrange: a command in flight, whose callback the test holds back, before the list is read or right after it.
        var simulator = CreateSimulator();
        var busy = new BusyLine(simulator);
        await using var controller = await ConnectAsync(simulator);
        Task command;
        Task<ZWaveNetworkOperation> start;
        using var cancellation = new CancellationTokenSource();
        if (isListRead)
        {
            var blocked = busy.BlockAfter(FunctionId.GetSerialApiInitData, controller, 21);
            start = controller.StartRemoveNodeAsync(Window, cancellation.Token);
            command = await blocked.WaitAsync(TestTimeouts.Default);
        }
        else
        {
            command = busy.Block(controller, 21);
            start = controller.StartRemoveNodeAsync(Window, cancellation.Token);
        }

        // Act
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => start.WaitAsync(TestTimeouts.Default));
        await AsyncTestHelpers.WaitUntilAsync(() => controller.NetworkManagementState == ZWaveNetworkManagementState.Ready);
        busy.Release();
        await command.WaitAsync(TestTimeouts.Default);
        await controller.Nodes[21].PingAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(0, simulator.CountStarts(Function));
        Assert.Empty(simulator.GetStops(Function));
    }

    [Theory]
    [InlineData(null, ZWaveNetworkOperationOutcome.NoDevice)]
    [InlineData(false, ZWaveNetworkOperationOutcome.NoDevice)]
    [InlineData(true, ZWaveNetworkOperationOutcome.Unclear)]
    public async Task WhenTheStartIsCanceledAfterItWasWritten_ThenTheControllerIsStoppedAndOnlyItsOwnLearnReadyMayCrossTheStop(bool? learnReadyHasStopId, ZWaveNetworkOperationOutcome expected)
    {
        // Arrange
        var simulator = CreateSimulator();
        simulator.Management.ReportsReady = false;
        simulator.Management.StopAnswer = null;
        await using var controller = await ConnectAsync(simulator);
        using var cancellation = new CancellationTokenSource();
        var start = controller.StartRemoveNodeAsync(Window, cancellation.Token);
        await AsyncTestHelpers.WaitUntilAsync(() => simulator.CountStarts(Function) == 1);

        // Act
        await cancellation.CancelAsync();
        var exception = await Assert.ThrowsAsync<ZWaveNetworkOperationException>(() => start.WaitAsync(TestTimeouts.Default));
        await simulator.WaitForStopAsync(Function);
        if (learnReadyHasStopId is { } hasStopId)
        {
            var callbackId = hasStopId ? simulator.Management.StopCallbackId : simulator.Management.StartCallbackId;
            simulator.Management.SendCallback(Function, callbackId, SimulatedNetworkManagement.LearnReady);
        }

        simulator.Management.SendCallback(Function, simulator.Management.StopCallbackId, SimulatedNetworkManagement.Done);
        var result = await exception.Operation.Completion.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.IsType<OperationCanceledException>(exception.InnerException);
        Assert.Equal(new ZWaveNetworkOperationResult(expected, null, false, true), result);
        Assert.Equal(SimulatedControllerMode.Idle, simulator.Management.Mode);
        Assert.Equal([simulator.Management.StopCallbackId, 0], simulator.GetStops(Function));
    }

    [Fact]
    public async Task WhenNoDeviceIsFoundInTheWindow_ThenTheControllerIsStoppedAndNothingChanged()
    {
        // Arrange
        var simulator = CreateSimulator();
        await using var controller = await ConnectAsync(simulator);
        var operation = await controller.StartRemoveNodeAsync(Window).WaitAsync(TestTimeouts.Default);

        // Act
        await simulator.PassAsync(Window);
        var result = await operation.Completion.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(new ZWaveNetworkOperationResult(ZWaveNetworkOperationOutcome.NoDevice, null, false, true), result);
        Assert.False(operation.IsDeviceFound);
        Assert.Equal([simulator.Management.StopCallbackId, 0], simulator.GetStops(Function));
        Assert.NotEqual(simulator.Management.StartCallbackId, simulator.Management.StopCallbackId);
        Assert.NotEqual(0, simulator.Management.StartCallbackId);
    }

    [Theory]
    [InlineData(FunctionId.AddNodeToNetwork, 60, 0, 0, 0, 60)]
    [InlineData(FunctionId.AddNodeToNetwork, 60, 0, 0, 8, 52)]
    [InlineData(FunctionId.RemoveNodeFromNetwork, 60, 0, 0, 8, 52)]
    [InlineData(FunctionId.RemoveNodeFromNetwork, 17, 0, 0, 8, 17)]
    [InlineData(FunctionId.AddNodeToNetwork, 60, 15, 0, 8, 52)]
    [InlineData(FunctionId.RemoveNodeFromNetwork, 57, 15, 4, 8, 48)]
    public async Task WhenTheControllerIsReady_ThenTheWindowEndsAfterItsTimeButAtMost60SecondsAfterTheStartWasTaken(byte function, int window, int queued, int repeated, int ready, int expected)
    {
        // Arrange: another command holds up the start, the first write of the start fails, and LEARN_READY is slow.
        var simulator = CreateSimulator();
        simulator.Management.ReportsReady = false;
        simulator.Management.StopAnswer = null;
        var busy = new BusyLine(simulator);
        await using var controller = await simulator.ConnectAsync(ReadyOptions).WaitAsync(TestTimeouts.Default);
        var blocked = busy.BlockAfter(FunctionId.GetSerialApiInitData, controller, 21);
        var isRejected = repeated == 0;
        simulator.Stick.AcknowledgementHandler = request =>
        {
            var rejects = !isRejected && request.Function == function;
            isRejected |= rejects;
            return rejects ? FakeAcknowledgement.Nak : null;
        };
        var start = StartAsync(controller, function, TimeSpan.FromSeconds(window));
        var command = await blocked.WaitAsync(TestTimeouts.Default);

        // Each wait ends once the ACK of the request before it was handled, so that its time doesn't pass.
        await simulator.Time.WaitForTimerAsync(ReadyOptions.SendDataAbortTimeout);
        simulator.Time.Advance(TimeSpan.FromSeconds(queued));
        busy.Release();
        await command.WaitAsync(TestTimeouts.Default);
        if (repeated != 0)
        {
            await simulator.Time.WaitForTimerAsync(TimeSpan.FromMilliseconds(100));
            simulator.Time.Advance(TimeSpan.FromSeconds(repeated));
        }

        await simulator.Time.WaitForTimerAsync(NetworkOperationLimits.Ready);
        simulator.Time.Advance(TimeSpan.FromSeconds(ready));

        // Act
        simulator.Management.SendProgress(SimulatedNetworkManagement.LearnReady);
        var operation = await start.WaitAsync(TestTimeouts.Default);
        var deadline = operation.Deadline;
        var expectedWindow = TimeSpan.FromSeconds(expected);
        var expectedDeadline = simulator.Time.GetUtcNow() + expectedWindow;
        await simulator.PassAsync(expectedWindow);
        await simulator.WaitForStopAsync(function);

        // Assert
        Assert.Equal(expectedDeadline, deadline);
        Assert.Equal((ZWaveNetworkOperationStep.Finishing, null), (operation.Step, operation.Deadline));
    }

    [Fact]
    public async Task WhenAnOperationFailsUnexpectedly_ThenTheControllerIsStillStopped()
    {
        // Arrange
        var simulator = CreateSimulator();
        await using var controller = await ConnectAsync(simulator);
        simulator.Time.FailNextTimer(Window, new InvalidOperationException("The timer failed."));

        // Act
        var operation = await controller.StartRemoveNodeAsync(Window).WaitAsync(TestTimeouts.Default);
        var result = await operation.Completion.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(new ZWaveNetworkOperationResult(ZWaveNetworkOperationOutcome.Unclear, null, false, true), result);
        Assert.Equal(SimulatedControllerMode.Idle, simulator.Management.Mode);
        Assert.Equal(new byte[] { 0 }, simulator.GetStops(Function));
    }

    [Fact]
    public async Task WhenTheStopWaitsForACommand_ThenItIsWrittenBeforeTheWaitingOnesAndTheLimitOfItsAnswerStartsWithItsAck()
    {
        // Arrange: the command in flight takes longer than the answer may take.
        var simulator = CreateSimulator();
        var busy = new BusyLine(simulator);
        var options = SimulatedOperations.Enabled with { CallbackTimeout = TimeSpan.FromSeconds(55), SendDataAbortTimeout = TimeSpan.FromSeconds(45) };
        await using var controller = await simulator.ConnectAsync(options).WaitAsync(TestTimeouts.Default);
        var operation = await controller.StartRemoveNodeAsync(Window).WaitAsync(TestTimeouts.Default);
        var command = busy.Block(controller, 21);
        var waiting = controller.Network.Driver.SendRequestAsync(FunctionId.GetControllerCapabilities, default, CancellationToken.None);
        var frames = simulator.Stick.ReceivedDataFrames.Count;

        // Act: the STOP is queued when its limit starts.
        operation.RequestStop();
        try
        {
            await simulator.Time.WaitForTimerAsync(NetworkOperationLimits.Cleanup);
            simulator.Time.Advance(NetworkOperationLimits.StopAnswer + TimeSpan.FromSeconds(10));
        }
        finally
        {
            busy.Release();
        }

        var result = await operation.Completion.WaitAsync(TestTimeouts.Default);
        await Task.WhenAll(command, waiting).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(Function, simulator.Stick.ReceivedDataFrames[frames].Function);
        Assert.Equal(ZWaveNetworkOperationOutcome.NoDevice, result.Outcome);
    }

    [Theory]
    [InlineData(SimulatedNetworkManagement.Done, false, ZWaveNetworkOperationOutcome.NoDevice)]
    [InlineData(SimulatedNetworkManagement.Done, true, ZWaveNetworkOperationOutcome.Unclear)]
    [InlineData(SimulatedNetworkManagement.Failed, false, ZWaveNetworkOperationOutcome.NoDevice)]
    [InlineData(SimulatedNetworkManagement.ProtocolDone, false, ZWaveNetworkOperationOutcome.NoDevice)]
    public async Task WhenTheOperationIsStopped_ThenOnlyAnAnswerToTheStopAndTheSameListProveThatNoDeviceWasFound(byte answer, bool isListChanged, ZWaveNetworkOperationOutcome expectedOutcome)
    {
        // Arrange
        var simulator = CreateSimulator();
        simulator.Management.StopAnswer = answer;
        await using var controller = await ConnectAsync(simulator);
        var operation = await controller.StartRemoveNodeAsync(Window).WaitAsync(TestTimeouts.Default);
        if (isListChanged)
        {
            simulator.RemoveNetworkNode(20);
        }

        // Act
        operation.RequestStop();
        var result = await operation.Completion.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(expectedOutcome, result.Outcome);
        Assert.Equal(SimulatedControllerMode.Idle, simulator.Management.Mode);
    }

    [Fact]
    public async Task WhenTheAnswerToTheStopIsMissing_ThenTheOutcomeIsUnclear()
    {
        // Arrange
        var simulator = CreateSimulator();
        simulator.Management.StopAnswer = null;
        await using var controller = await ConnectAsync(simulator);
        var operation = await controller.StartRemoveNodeAsync(Window).WaitAsync(TestTimeouts.Default);

        // Act: the limit of the answer starts with the ACK of the STOP.
        operation.RequestStop();
        await simulator.PassAsync(NetworkOperationLimits.StopAnswer);
        var result = await operation.Completion.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(new ZWaveNetworkOperationResult(ZWaveNetworkOperationOutcome.Unclear, null, false, true), result);
        Assert.Equal(SimulatedControllerMode.Idle, simulator.Management.Mode);
    }

    [Fact]
    public async Task WhenADeviceIsFoundBeforeTheAnswerToTheStop_ThenItIsFollowedAndThatAnswerDoesNotCount()
    {
        // Arrange
        var simulator = CreateSimulator();
        simulator.Management.StopAnswer = null;
        simulator.Management.StopEndsMode = false;
        await using var controller = await ConnectAsync(simulator);
        var operation = await controller.StartRemoveNodeAsync(Window).WaitAsync(TestTimeouts.Default);
        operation.RequestStop();
        await simulator.WaitForStopAsync(Function);

        // Act
        simulator.Management.SendProgress(SimulatedNetworkManagement.NodeFound);
        simulator.Management.SendNodeId(20);
        simulator.Management.SendCallback(Function, simulator.Management.StopCallbackId, SimulatedNetworkManagement.Done);
        await AsyncTestHelpers.WaitUntilAsync(() => operation.NodeId == 20);
        await controller.Network.InvokeAsync(() => { }).WaitAsync(TestTimeouts.Default);
        var stepAfterTheAnswer = operation.Step;
        simulator.RemoveNetworkNode(20);
        simulator.Management.StopEndsMode = true;
        simulator.Management.SendProgress(SimulatedNetworkManagement.Done);
        var result = await operation.Completion.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(ZWaveNetworkOperationStep.Finishing, stepAfterTheAnswer);
        Assert.Equal(new ZWaveNetworkOperationResult(ZWaveNetworkOperationOutcome.Removed, 20, false, true), result);
        Assert.Equal(SimulatedControllerMode.Idle, simulator.Management.Mode);
    }

    [Fact]
    public async Task WhenADeviceIsFoundWhileTheStopIsStillQueued_ThenTheStopIsNotSent()
    {
        // Arrange
        var simulator = CreateSimulator();
        var busy = new BusyLine(simulator);
        await using var controller = await ConnectAsync(simulator);
        var operation = await controller.StartRemoveNodeAsync(Window).WaitAsync(TestTimeouts.Default);
        var command = busy.Block(controller, 21);
        operation.RequestStop();
        await operation.WaitForStepAsync(ZWaveNetworkOperationStep.Finishing);

        // Act
        simulator.Management.SendProgress(SimulatedNetworkManagement.NodeFound);
        await operation.WaitForStepAsync(ZWaveNetworkOperationStep.DeviceFound);
        busy.Release();
        await command.WaitAsync(TestTimeouts.Default);
        simulator.Management.SendNodeId(20);
        await AsyncTestHelpers.WaitUntilAsync(() => operation.NodeId == 20);
        simulator.RemoveNetworkNode(20);
        simulator.Management.SendProgress(SimulatedNetworkManagement.Done);
        var result = await operation.Completion.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(ZWaveNetworkOperationOutcome.Removed, result.Outcome);
        Assert.Equal(new byte[] { 0 }, simulator.GetStops(Function));
    }

    [Fact]
    public async Task WhenTheOperationIsStoppedAfterADeviceWasFound_ThenItGoesOn()
    {
        // Arrange
        var simulator = CreateSimulator();
        await using var controller = await ConnectAsync(simulator);
        var operation = await controller.StartRemoveNodeAsync(Window).WaitAsync(TestTimeouts.Default);
        simulator.Management.SendProgress(SimulatedNetworkManagement.NodeFound);
        await operation.WaitForStepAsync(ZWaveNetworkOperationStep.DeviceFound);

        // Act
        operation.RequestStop();
        simulator.Management.SendNodeId(20);
        await operation.WaitForStepAsync(ZWaveNetworkOperationStep.Finishing);
        var stops = simulator.GetStops(Function);
        simulator.RemoveNetworkNode(20);
        simulator.Management.SendProgress(SimulatedNetworkManagement.Done);
        var result = await operation.Completion.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Empty(stops);
        Assert.True(operation.IsDeviceFound);
        Assert.Equal(ZWaveNetworkOperationOutcome.Removed, result.Outcome);
    }

    [Theory]
    [InlineData(true, 1_499, ZWaveNetworkOperationOutcome.Removed)]
    [InlineData(true, 1_500, ZWaveNetworkOperationOutcome.Unclear)]
    [InlineData(false, 13_999, ZWaveNetworkOperationOutcome.Removed)]
    [InlineData(false, 14_000, ZWaveNetworkOperationOutcome.Unclear)]
    public async Task WhenADeviceIsRemoved_ThenItsIdAndDoneTogetherHave14SecondsFromItsFirstCallback(bool isFound, int millisecondsAfterTheId, ZWaveNetworkOperationOutcome expectedOutcome)
    {
        // Arrange: NODE_FOUND 12.5 s before the ID, or the ID is the first callback and crosses a STOP, whose answer is missing.
        var simulator = CreateSimulator();
        simulator.Management.StopAnswer = null;
        await using var controller = await ConnectAsync(simulator);
        var operation = await controller.StartRemoveNodeAsync(Window).WaitAsync(TestTimeouts.Default);
        if (isFound)
        {
            simulator.Management.SendProgress(SimulatedNetworkManagement.NodeFound);
            await operation.WaitForStepAsync(ZWaveNetworkOperationStep.DeviceFound);
        }
        else
        {
            // Until the ACK of the STOP was handled, so that its time doesn't pass.
            operation.RequestStop();
            await simulator.Time.WaitForTimerAsync(NetworkOperationLimits.StopAnswer);
        }

        simulator.Time.Advance(TimeSpan.FromMilliseconds(12_500));
        simulator.Management.SendNodeId(20);
        await simulator.Time.WaitForTimerAsync(isFound ? TimeSpan.FromMilliseconds(1_500) : TimeSpan.FromSeconds(14));
        simulator.RemoveNetworkNode(20);

        // Act: a late DONE doesn't count and does not end the wait for the answer to the STOP after the missed limit.
        simulator.Time.Advance(TimeSpan.FromMilliseconds(millisecondsAfterTheId));
        if (expectedOutcome == ZWaveNetworkOperationOutcome.Unclear)
        {
            await simulator.WaitForStopAsync(Function, isFound ? 1 : 2);
        }

        simulator.Management.SendProgress(SimulatedNetworkManagement.Done);
        if (expectedOutcome == ZWaveNetworkOperationOutcome.Unclear)
        {
            simulator.Management.SendCallback(Function, simulator.Management.StopCallbackId, SimulatedNetworkManagement.Done);
        }

        var result = await operation.Completion.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(new ZWaveNetworkOperationResult(expectedOutcome, 20, false, true), result);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenAStopAfterAnErrorIsNotAnswered_ThenTheOperationEndsAfterItsLimit(bool isFound)
    {
        // Arrange
        var simulator = CreateSimulator();
        simulator.Management.StopAnswer = null;
        await using var controller = await ConnectAsync(simulator);
        var operation = await controller.StartRemoveNodeAsync(Window).WaitAsync(TestTimeouts.Default);
        if (isFound)
        {
            simulator.Management.SendProgress(SimulatedNetworkManagement.NodeFound);
        }

        // Act
        simulator.Management.SendProgress(SimulatedNetworkManagement.Failed);
        await simulator.PassAsync(NetworkOperationLimits.StopAnswer);
        var result = await operation.Completion.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(new ZWaveNetworkOperationResult(ZWaveNetworkOperationOutcome.Unclear, null, false, true), result);
        Assert.Equal(isFound, operation.IsDeviceFound);
        Assert.Equal([simulator.Management.StopCallbackId, 0], simulator.GetStops(Function));
    }

    [Theory]
    [InlineData(SimulatedNetworkManagement.Failed)]
    [InlineData(0x23)]
    public async Task WhenTheControllerReportsAFailureOrAnUnexpectedStatusBeforeItIsReady_ThenTheStartFailsWithTheCleanupOnly(byte status)
    {
        // Arrange
        var simulator = CreateSimulator();
        simulator.Management.ReportsReady = false;
        await using var controller = await ConnectAsync(simulator);
        var start = controller.StartRemoveNodeAsync(Window);
        await AsyncTestHelpers.WaitUntilAsync(() => simulator.CountStarts(Function) == 1);

        // Act
        simulator.Management.SendProgress(status);
        var exception = await Assert.ThrowsAsync<ZWaveNetworkOperationException>(() => start.WaitAsync(TestTimeouts.Default));
        var result = await exception.Operation.Completion.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(ZWaveNetworkOperationOutcome.Unclear, result.Outcome);
        Assert.Equal(SimulatedControllerMode.Idle, simulator.Management.Mode);
        Assert.Equal(new byte[] { 0 }, simulator.GetStops(Function));
    }

    [Fact]
    public async Task WhenCallbacksAreRepeatedOrBelongToAnotherOperation_ThenTheyAreIgnoredAndLoggedAtDebug()
    {
        // Arrange
        var logger = new RecordingLogger();
        var simulator = CreateSimulator();
        await using var controller = await simulator.ConnectAsync(SimulatedOperations.Enabled, new RecordingLoggerFactory(logger)).WaitAsync(TestTimeouts.Default);
        simulator.Management.SendCallback(Function, 0x42, SimulatedNetworkManagement.Failed);
        await AsyncTestHelpers.WaitUntilAsync(() => logger.Entries.Any(entry => entry is { Level: LogLevel.Debug, Message: "Ignored a callback of function 0x4B: no operation runs." }));
        var operation = await controller.StartRemoveNodeAsync(Window).WaitAsync(TestTimeouts.Default);
        var otherId = (byte)(simulator.Management.StartCallbackId + 1);

        // Act
        simulator.Management.SendCallback(Function, otherId, SimulatedNetworkManagement.Failed);
        simulator.Management.SendCallback(Function, 0, SimulatedNetworkManagement.Failed);
        simulator.Management.SendCallback(FunctionId.AddNodeToNetwork, simulator.Management.StartCallbackId, SimulatedNetworkManagement.Failed);
        simulator.Stick.SendFrame(FrameType.Request, Function, simulator.Management.StartCallbackId);
        simulator.Management.SendProgress(SimulatedNetworkManagement.LearnReady);
        simulator.Management.SendProgress(SimulatedNetworkManagement.NodeFound);
        simulator.Management.SendProgress(SimulatedNetworkManagement.NodeFound);
        simulator.Management.SendNodeId(20);
        simulator.Management.SendNodeId(20);
        await operation.WaitForStepAsync(ZWaveNetworkOperationStep.Finishing);
        simulator.RemoveNetworkNode(20);
        simulator.Management.SendProgress(SimulatedNetworkManagement.Done);
        var result = await operation.Completion.WaitAsync(TestTimeouts.Default);
        simulator.Management.SendProgress(SimulatedNetworkManagement.Done);

        // Assert
        Assert.Equal(ZWaveNetworkOperationOutcome.Removed, result.Outcome);
        Assert.Equal(4 + 3, logger.Entries.Count(entry => entry.Level == LogLevel.Debug && entry.Message.EndsWith("belongs to another operation.", StringComparison.Ordinal)));
        Assert.Empty(logger.Warnings);
    }

    [Fact]
    public async Task WhenTheFinalStopIsNotConfirmed_ThenTheListStillDecidesAndTheStateIsBlocked()
    {
        // Arrange
        var simulator = CreateSimulator();
        await using var controller = await ConnectAsync(simulator);
        var operation = await StartAndReportAsync(controller, simulator, 20);
        simulator.RejectFinalStops();

        // Act
        simulator.RemoveNetworkNode(20);
        simulator.Management.SendProgress(SimulatedNetworkManagement.Done);
        await simulator.PassRetransmissionsAsync(requests: 3);
        var result = await operation.Completion.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(new ZWaveNetworkOperationResult(ZWaveNetworkOperationOutcome.Removed, 20, false, false), result);
        Assert.Equal(ZWaveNetworkManagementState.Blocked, controller.NetworkManagementState);
        Assert.Equal(9, simulator.GetStops(Function).Length);
        await Assert.ThrowsAsync<InvalidOperationException>(() => controller.StartRemoveNodeAsync(Window));
        Assert.True(await controller.Nodes[21].PingAsync().WaitAsync(TestTimeouts.Default));

        // The disposal sends the STOP again, and the time does not pass any more.
        simulator.Stick.AcknowledgementHandler = null;
    }

    [Fact]
    public async Task WhenAnotherCommandKeepsTheLineBusyPastTheCleanupLimit_ThenTheOperationEndsBlocked()
    {
        // Arrange: the command takes longer than the cleanup limit.
        var simulator = CreateSimulator();
        var busy = new BusyLine(simulator);
        var options = SimulatedOperations.Enabled with { CallbackTimeout = TimeSpan.FromSeconds(90), SendDataAbortTimeout = TimeSpan.FromSeconds(85) };
        await using var controller = await simulator.ConnectAsync(options).WaitAsync(TestTimeouts.Default);
        var operation = await StartAndReportAsync(controller, simulator, 20);
        var command = busy.Block(controller, 21);

        // Act: the list waits for the same command, so it is read once the command ended.
        simulator.RemoveNetworkNode(20);
        simulator.Management.SendProgress(SimulatedNetworkManagement.Done);
        await simulator.PassAsync(NetworkOperationLimits.Cleanup);
        await operation.WaitForStepAsync(ZWaveNetworkOperationStep.CheckingNodes);
        busy.Release();
        await command.WaitAsync(TestTimeouts.Default);
        var result = await operation.Completion.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(new ZWaveNetworkOperationResult(ZWaveNetworkOperationOutcome.Removed, 20, false, false), result);
        Assert.Equal(ZWaveNetworkManagementState.Blocked, controller.NetworkManagementState);
    }

    [Fact]
    public async Task WhenOperationsRunOneAfterTheOther_ThenEachHasAnotherCallbackId()
    {
        // Arrange
        var simulator = CreateSimulator();
        await using var controller = await ConnectAsync(simulator);
        var callbackIds = new List<byte>();

        // Act
        for (var round = 0; round < 3; round++)
        {
            var operation = await controller.StartRemoveNodeAsync(Window).WaitAsync(TestTimeouts.Default);
            callbackIds.Add(simulator.Management.StartCallbackId);
            operation.RequestStop();
            await operation.Completion.WaitAsync(TestTimeouts.Default);
            callbackIds.Add(simulator.Management.StopCallbackId);
        }

        // Assert
        Assert.DoesNotContain((byte)0, callbackIds);
        Assert.All(callbackIds.Zip(callbackIds.Skip(1)), pair => Assert.NotEqual(pair.First, pair.Second));
    }

    private static SimulatedController CreateSimulator() => new(SimulatedNodes.BinarySwitch(20), SimulatedNodes.BinarySwitch(21));

    private static Task<ZWaveController> ConnectAsync(SimulatedController simulator) =>
        simulator.ConnectAsync(SimulatedOperations.Enabled).WaitAsync(TestTimeouts.Default);

    private static Task<ZWaveNetworkOperation> StartAsync(ZWaveController controller, byte function, TimeSpan window) =>
        function == FunctionId.AddNodeToNetwork
            ? controller.StartAddNodeAsync(window, onNodeIdAssigned: null)
            : controller.StartRemoveNodeAsync(window);

    private static async Task<ZWaveNetworkOperation> StartAndReportAsync(ZWaveController controller, SimulatedController simulator, byte nodeId)
    {
        var operation = await controller.StartRemoveNodeAsync(Window).WaitAsync(TestTimeouts.Default);
        simulator.Management.SendProgress(SimulatedNetworkManagement.NodeFound);
        simulator.Management.SendNodeId(nodeId);
        await operation.WaitForStepAsync(ZWaveNetworkOperationStep.Finishing);
        return operation;
    }
}
