using Namotion.Interceptor.Testing;
using Namotion.ZWave.Network;
using Namotion.ZWave.SerialApi;
using Namotion.ZWave.Tests.Testing.Simulation;

namespace Namotion.ZWave.Tests.Network;

public class StopOnDisposalTests
{
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(119);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenDisposedWhileAnotherCommandIsSent_ThenTheStopWaitsForItWithinItsLimit(bool isReleased)
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var busy = new BusyLine(simulator);
        var controller = await ConnectAsync(simulator);
        var operation = await controller.StartRemoveNodeAsync(Window).WaitAsync(TestTimeouts.Default);
        var command = busy.Block(controller, 20);
        var timers = simulator.Time.Timers.Count(timer => timer.DueTime == NetworkOperationLimits.StopOnDisposal);

        // Act
        var disposal = controller.DisposeAsync().AsTask();
        await simulator.Time.WaitForTimerAsync(NetworkOperationLimits.StopOnDisposal, timers + 1);
        var isClosedBefore = !simulator.Stick.HasOpenStream;
        if (isReleased)
        {
            busy.Release();
        }
        else
        {
            simulator.Time.Advance(NetworkOperationLimits.StopOnDisposal);
        }

        await disposal.WaitAsync(TestTimeouts.Default);
        var result = await operation.Completion.WaitAsync(TestTimeouts.Default);
        var modeAfterDisposal = simulator.Management.Mode;
        await Record.ExceptionAsync(() => command.WaitAsync(TestTimeouts.Default));
        await using var next = await ConnectAsync(simulator);

        // Assert
        Assert.False(isClosedBefore);
        Assert.Equal(new ZWaveNetworkOperationResult(ZWaveNetworkOperationOutcome.Unclear, null, false, isReleased), result);
        Assert.Equal(isReleased ? SimulatedControllerMode.Idle : SimulatedControllerMode.Removing, modeAfterDisposal);
        Assert.Equal(SimulatedControllerMode.Idle, simulator.Management.Mode);
        Assert.Equal(ZWaveNetworkManagementState.Ready, next.NetworkManagementState);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenDisposedWhileAnAnswerIsMissing_ThenTheStopWaitsForItWithinItsLimit(bool isAnswered)
    {
        // Arrange: the ACK of the start is missing, but its callback arrived. The ping is sent after the start ended.
        var acknowledgementTimeout = SimulatedOperations.Enabled.AcknowledgementTimeout;
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var controller = await ConnectAsync(simulator);
        var passLostAck = simulator.LoseAckOfStart(FunctionId.AddNodeToNetwork);
        var operation = await controller.StartAddNodeAsync(Window, onNodeIdAssigned: null).WaitAsync(TestTimeouts.Default);
        await passLostAck();
        await controller.Nodes[20].PingAsync().WaitAsync(TestTimeouts.Default);
        var elapsed = simulator.Time.Elapsed;
        var timers = simulator.Time.Timers.Count(timer => timer.DueTime == acknowledgementTimeout);

        // Act
        var disposal = controller.DisposeAsync().AsTask();
        await simulator.Time.WaitForTimerAsync(acknowledgementTimeout, timers + 1);
        var stopsBefore = simulator.GetStops(FunctionId.AddNodeToNetwork);
        if (isAnswered)
        {
            simulator.Stick.SendToHost(FrameHeader.Ack);
        }
        else
        {
            simulator.Time.Advance(acknowledgementTimeout);
        }

        await disposal.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Empty(stopsBefore);
        Assert.Equal(1, simulator.CountStarts(FunctionId.AddNodeToNetwork));
        Assert.Equal(
            new ZWaveNetworkOperationResult(ZWaveNetworkOperationOutcome.Unclear, null, false, true),
            await operation.Completion.WaitAsync(TestTimeouts.Default));
        Assert.Equal(SimulatedControllerMode.Idle, simulator.Management.Mode);
        Assert.Equal(isAnswered ? TimeSpan.Zero : acknowledgementTimeout, simulator.Time.Elapsed - elapsed);
        Assert.True(acknowledgementTimeout < NetworkOperationLimits.StopOnDisposal);
    }

    [Fact]
    public async Task WhenDisposedWhileTheStartIsQueued_ThenNeitherItNorAStopIsSent()
    {
        // Arrange: the command is in flight right after the node list, before the start.
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var busy = new BusyLine(simulator);
        var controller = await ConnectAsync(simulator);
        var blocked = busy.BlockAfter(FunctionId.GetSerialApiInitData, controller, 20);
        var start = controller.StartAddNodeAsync(Window, onNodeIdAssigned: null);
        var command = await blocked.WaitAsync(TestTimeouts.Default);

        // Act
        await controller.DisposeAsync().AsTask().WaitAsync(TestTimeouts.Default);

        // Assert
        await Assert.ThrowsAsync<ObjectDisposedException>(() => start.WaitAsync(TestTimeouts.Default));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => command.WaitAsync(TestTimeouts.Default));
        Assert.Equal(0, simulator.CountStarts(FunctionId.AddNodeToNetwork));
        Assert.Empty(simulator.GetStops(FunctionId.AddNodeToNetwork));
    }

    [Fact]
    public async Task WhenTheStartIsSettledWhileItIsQueued_ThenItNeedsNoStopAndIsNeverWritten()
    {
        // Arrange: the command is in flight right after the node list, before the start.
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var busy = new BusyLine(simulator);
        await using var controller = await ConnectAsync(simulator);
        var operation = new AddNodeOperation(controller.Network.Management, Window, onNodeIdAssigned: null);
        var blocked = busy.BlockAfter(FunctionId.GetSerialApiInitData, controller, 20);
        _ = operation.StartAsync(CancellationToken.None);
        var command = await blocked.WaitAsync(TestTimeouts.Default);

        // Act: what the disposal does before it decides whether to send a STOP.
        var function = operation.SettleStart();
        busy.Release();
        await command.WaitAsync(TestTimeouts.Default);
        await controller.Nodes[20].PingAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Null(function);
        Assert.Equal(0, simulator.CountStarts(FunctionId.AddNodeToNetwork));
    }

    [Fact]
    public async Task WhenTheFinalStopOfAnEndedOperationWasNotConfirmed_ThenTheDisposalSendsItAgain()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var controller = await ConnectAsync(simulator);
        var operation = await controller.StartRemoveNodeAsync(Window).WaitAsync(TestTimeouts.Default);
        simulator.Management.StopEndsMode = false;
        simulator.RejectFinalStops();
        operation.RequestStop();
        await simulator.PassRetransmissionsAsync(requests: 3);
        var result = await operation.Completion.WaitAsync(TestTimeouts.Default);
        simulator.Stick.AcknowledgementHandler = null;
        simulator.Management.StopEndsMode = true;
        var modeBefore = simulator.Management.Mode;

        // Act
        await controller.DisposeAsync().AsTask().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.False(result.IsStopConfirmed);
        Assert.Equal(SimulatedControllerMode.Removing, modeBefore);
        Assert.Equal(SimulatedControllerMode.Idle, simulator.Management.Mode);
    }

    [Fact]
    public async Task WhenEveryOperationWasStopped_ThenTheDisposalSendsNoStop()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.Dead(9));
        simulator.Management.FailedNodeIds.Add(9);
        var controller = await ConnectAsync(simulator);
        var operation = await controller.StartRemoveNodeAsync(Window).WaitAsync(TestTimeouts.Default);
        operation.RequestStop();
        await operation.Completion.WaitAsync(TestTimeouts.Default);
        var stops = simulator.GetStops(FunctionId.RemoveNodeFromNetwork);
        var removal = await controller.StartRemoveFailedNodeAsync(9).WaitAsync(TestTimeouts.Default);

        // Act
        await controller.DisposeAsync().AsTask().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(stops, simulator.GetStops(FunctionId.RemoveNodeFromNetwork));
        Assert.Empty(simulator.GetStops(FunctionId.AddNodeToNetwork));
        Assert.Equal(
            new ZWaveNetworkOperationResult(ZWaveNetworkOperationOutcome.Unclear, 9, false, true),
            await removal.Completion.WaitAsync(TestTimeouts.Default));
    }

    [Fact]
    public async Task WhenDisposedWhileTheCallerHandlesTheAssignedId_ThenTheDisposalDoesNotWaitForIt()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20), SimulatedNodes.BinarySwitch(24));
        simulator.SetNetworkNodes(20);
        var controller = await ConnectAsync(simulator);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var operation = await controller.StartAddNodeAsync(Window, _ => gate.Task).WaitAsync(TestTimeouts.Default);
        simulator.FinishAdd(24);
        await operation.WaitForStepAsync(ZWaveNetworkOperationStep.CheckingNodes);

        // Act
        await controller.DisposeAsync().AsTask().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(ZWaveNetworkOperationOutcome.Unclear, (await operation.Completion.WaitAsync(TestTimeouts.Default)).Outcome);
        Assert.False(controller.Nodes.ContainsKey(24));
        gate.SetResult();
    }

    [Fact]
    public async Task WhenTheStartAndTheDisposalRace_ThenTheControllerIsNeverLeftInAMode()
    {
        for (var round = 0; round < 50; round++)
        {
            // Arrange
            var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
            var controller = await ConnectAsync(simulator);
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var disposal = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() =>
            {
                gate.Task.Wait(TestTimeouts.Default);
                return controller.DisposeAsync().AsTask();
            });
            var start = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() =>
            {
                gate.Task.Wait(TestTimeouts.Default);
                return (Task)controller.StartAddNodeAsync(Window, onNodeIdAssigned: null);
            });

            // Act
            gate.SetResult();
            await disposal.WaitAsync(TestTimeouts.Default);
            var exception = await Record.ExceptionAsync(() => start.WaitAsync(TestTimeouts.Default));

            // Assert: a start that returned was also stopped.
            Assert.Equal(SimulatedControllerMode.Idle, simulator.Management.Mode);
            Assert.True(exception is null or ObjectDisposedException or ZWaveNetworkOperationException, exception?.ToString());
        }
    }

    private static Task<ZWaveController> ConnectAsync(SimulatedController simulator) =>
        simulator.ConnectAsync(SimulatedOperations.Enabled).WaitAsync(TestTimeouts.Default);
}
