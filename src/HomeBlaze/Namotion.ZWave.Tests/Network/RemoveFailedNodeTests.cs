using Namotion.Interceptor.Testing;
using Namotion.ZWave.Network;
using Namotion.ZWave.SerialApi;
using Namotion.ZWave.Tests.Testing;
using Namotion.ZWave.Tests.Testing.Simulation;

namespace Namotion.ZWave.Tests.Network;

public class RemoveFailedNodeTests
{
    private const byte Function = FunctionId.RemoveFailedNode;
    private static readonly TimeSpan ResponseTimeout = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task WhenADeadNodeIsOnTheFailedList_ThenItIsPingedOnceAndRemoved()
    {
        // Arrange
        var simulator = CreateSimulator(SimulatedNodes.Dead(9));
        await using var controller = await ConnectAsync(simulator);

        // Act
        var operation = await controller.StartRemoveFailedNodeAsync(9).WaitAsync(TestTimeouts.Default);
        await operation.WaitForStepAsync(ZWaveNetworkOperationStep.Finishing);
        operation.RequestStop();
        var restart = Record.Exception(() => operation.RestartWindow(TimeSpan.FromMinutes(1)));
        var state = controller.NetworkManagementState;
        simulator.RemoveNetworkNode(9);
        simulator.Management.SendFailedRemovalCallback(1);
        var result = await operation.Completion.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(new ZWaveNetworkOperationResult(ZWaveNetworkOperationOutcome.Removed, 9, false, true), result);
        Assert.IsType<InvalidOperationException>(restart);
        Assert.Equal(ZWaveNetworkManagementState.Running, state);
        Assert.Equal(ZWaveNetworkManagementState.Ready, controller.NetworkManagementState);
        Assert.Contains((byte)9, controller.Nodes.Keys);

        // The ping may search a route, so that a node behind repeaters is not taken for a failed one.
        var ping = Assert.Single(simulator.Stick.ReceivedDataFrames, frame => frame.Function == FunctionId.SendData);
        Assert.Equal(new byte[] { 9, 1, 0x00, 0x25 }, ping.Payload[..4]);
        Assert.Empty(simulator.GetStops(FunctionId.AddNodeToNetwork));
        Assert.Empty(simulator.GetStops(FunctionId.RemoveNodeFromNetwork));
    }

    [Fact]
    public async Task WhenASleepingNodeIsOnTheFailedList_ThenItIsPingedWhileItSleepsAndRemoved()
    {
        // Arrange
        var simulator = CreateSimulator(SimulatedNodes.SleepingSensor(9));
        simulator.Management.FailedRemovalStatus = 1;
        await using var controller = await ConnectAsync(simulator);

        // Act
        var operation = await controller.StartRemoveFailedNodeAsync(9).WaitAsync(TestTimeouts.Default);
        var result = await operation.Completion.WaitAsync(TestTimeouts.Default);

        // Assert: the simulated controller reports the removal, but still lists the node.
        Assert.Equal(ZWaveNetworkOperationOutcome.Unclear, result.Outcome);
        Assert.Single(simulator.Stick.ReceivedDataFrames, frame => frame.Function == FunctionId.SendData);
    }

    [Theory]
    [InlineData(1, new byte[] { 20 }, ZWaveNetworkOperationOutcome.Removed)]
    [InlineData(1, new byte[] { 9, 20 }, ZWaveNetworkOperationOutcome.Unclear)]
    [InlineData(1, new byte[0], ZWaveNetworkOperationOutcome.Unclear)]
    [InlineData(0, new byte[] { 9, 20 }, ZWaveNetworkOperationOutcome.NotRemoved)]
    [InlineData(2, new byte[] { 9, 20 }, ZWaveNetworkOperationOutcome.NotRemoved)]
    [InlineData(0, new byte[] { 20 }, ZWaveNetworkOperationOutcome.Unclear)]
    [InlineData(2, new byte[] { 20 }, ZWaveNetworkOperationOutcome.Unclear)]
    [InlineData(3, new byte[] { 9, 20 }, ZWaveNetworkOperationOutcome.Unclear)]
    public async Task WhenTheCallbackArrives_ThenItAndTheNodeListDecideTheOutcome(byte status, byte[] nodeIdsAfter, ZWaveNetworkOperationOutcome expectedOutcome)
    {
        // Arrange
        var simulator = CreateSimulator(SimulatedNodes.Dead(9));
        await using var controller = await ConnectAsync(simulator);
        var operation = await controller.StartRemoveFailedNodeAsync(9).WaitAsync(TestTimeouts.Default);

        // Act
        simulator.SetNetworkNodes(nodeIdsAfter);
        simulator.Management.SendFailedRemovalCallback(status);
        var result = await operation.Completion.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(new ZWaveNetworkOperationResult(expectedOutcome, 9, false, true), result);
        Assert.Equal(ZWaveNetworkManagementState.Ready, controller.NetworkManagementState);
    }

    [Fact]
    public async Task WhenTheNodeListAfterwardsCannotBeRead_ThenTheOutcomeIsUnclear()
    {
        // Arrange
        var simulator = CreateSimulator(SimulatedNodes.Dead(9));
        await using var controller = await ConnectAsync(simulator);
        var operation = await controller.StartRemoveFailedNodeAsync(9).WaitAsync(TestTimeouts.Default);

        // Act
        simulator.RemoveNetworkNode(9);
        simulator.InvalidNodeLists = 1;
        simulator.Management.SendFailedRemovalCallback(1);

        // Assert
        Assert.Equal(ZWaveNetworkOperationOutcome.Unclear, (await operation.Completion.WaitAsync(TestTimeouts.Default)).Outcome);
    }

    [Theory]
    [InlineData("invalid ID", 233, typeof(ArgumentOutOfRangeException), "nodeId")]
    [InlineData("own node", 1, typeof(InvalidOperationException), "Node 1 is the Z-Wave controller or not in the network.")]
    [InlineData("unknown node", 99, typeof(InvalidOperationException), "Node 99 is the Z-Wave controller or not in the network.")]
    [InlineData("answers", 9, typeof(InvalidOperationException), "Node 9 answered")]
    [InlineData("not on the failed list", 9, typeof(InvalidOperationException), "does not have node 9 on its failed list")]
    [InlineData("list unreadable", 9, typeof(ZWaveException), "invalid response to GetSerialApiInitData")]
    public async Task WhenACheckFails_ThenItsMessageIsThrownAndNothingIsRemoved(string failure, byte nodeId, Type exceptionType, string message)
    {
        // Arrange
        var simulator = CreateSimulator(failure == "answers" ? SimulatedNodes.BinarySwitch(9) : SimulatedNodes.Dead(9));
        await using var controller = await ConnectAsync(simulator);
        switch (failure)
        {
            case "not on the failed list":
                simulator.Management.FailedNodeIds.Clear();
                break;
            case "list unreadable":
                simulator.InvalidNodeLists = 1;
                break;
        }

        // Act
        var exception = await Record.ExceptionAsync(() => controller.StartRemoveFailedNodeAsync(nodeId).WaitAsync(TestTimeouts.Default));

        // Assert
        Assert.IsType(exceptionType, exception);
        Assert.Contains(message, exception.Message, StringComparison.Ordinal);
        Assert.Equal(ZWaveNetworkManagementState.Ready, controller.NetworkManagementState);
        Assert.DoesNotContain(simulator.Stick.ReceivedDataFrames, frame => frame.Function == Function);
    }

    [Theory]
    [InlineData(0x02, "the stick is not the primary controller")]
    [InlineData(0x04, "it got no callback ID")]
    [InlineData(0x08, "it did not find the device on its failed list")]
    [InlineData(0x10, "it is busy")]
    [InlineData(0x20, "it could not start the removal")]
    [InlineData(0x30, "it is busy, it could not start the removal")]
    [InlineData(0x40, "it answered with 0x40")]
    public async Task WhenTheControllerRefusesTheRemoval_ThenTheReasonIsThrownWithoutAnOperation(byte response, string reason)
    {
        // Arrange
        var simulator = CreateSimulator(SimulatedNodes.Dead(9));
        simulator.Management.FailedRemovalResponse = response;
        await using var controller = await ConnectAsync(simulator);

        // Act
        var exception = await Assert.ThrowsAsync<ZWaveControllerException>(() => controller.StartRemoveFailedNodeAsync(9).WaitAsync(TestTimeouts.Default));

        // Assert
        Assert.Equal($"The Z-Wave controller did not start to remove node 9: {reason}.", exception.Message);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.NetworkManagementState == ZWaveNetworkManagementState.Ready);
    }

    [Theory]
    [InlineData(true, ZWaveNetworkOperationOutcome.Removed)]
    [InlineData(false, ZWaveNetworkOperationOutcome.Unclear)]
    public async Task WhenTheResponseIsMissing_ThenTheStartFailsWithTheOperationThatStillWaitsForTheCallback(bool hasCallback, ZWaveNetworkOperationOutcome expectedOutcome)
    {
        // Arrange
        var simulator = CreateSimulator(SimulatedNodes.Dead(9));
        simulator.Management.FailedRemovalResponse = null;
        await using var controller = await ConnectAsync(simulator);
        var timers = 0;
        simulator.Stick.AcknowledgementHandler = request =>
        {
            // Counted before the host starts the timer of this response.
            timers = request.Function == Function ? simulator.Time.Timers.Count(timer => timer.DueTime == ResponseTimeout) : timers;
            return null;
        };

        // Act
        var start = controller.StartRemoveFailedNodeAsync(9);
        await AsyncTestHelpers.WaitUntilAsync(() => simulator.Stick.ReceivedDataFrames.Any(frame => frame.Function == Function));
        await simulator.PassAsync(ResponseTimeout, Volatile.Read(ref timers) + 1);
        var exception = await Assert.ThrowsAsync<ZWaveNetworkOperationException>(() => start.WaitAsync(TestTimeouts.Default));
        simulator.RemoveNetworkNode(9);
        if (hasCallback)
        {
            simulator.Management.SendFailedRemovalCallback(1);
        }
        else
        {
            await simulator.PassAsync(NetworkOperationLimits.FailedNodeRemoval);
        }

        var result = await exception.Operation.Completion.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.IsType<ZWaveTimeoutException>(exception.InnerException);
        Assert.Equal(expectedOutcome, result.Outcome);
    }

    [Theory]
    [InlineData(true, ZWaveNetworkOperationOutcome.Removed)]
    [InlineData(false, ZWaveNetworkOperationOutcome.Unclear)]
    public async Task WhenTheRemovalIsNotAcknowledged_ThenTheStartFailsWithTheOperationThatStillWaitsForTheCallback(bool hasCallback, ZWaveNetworkOperationOutcome expectedOutcome)
    {
        // Arrange
        var simulator = CreateSimulator(SimulatedNodes.Dead(9));
        simulator.Stick.AcknowledgementHandler = static request => request.Function == Function ? FakeAcknowledgement.Nak : null;
        await using var controller = await ConnectAsync(simulator);

        // Act
        var start = controller.StartRemoveFailedNodeAsync(9);
        await simulator.PassRetransmissionsAsync();
        var exception = await Assert.ThrowsAsync<ZWaveNetworkOperationException>(() => start.WaitAsync(TestTimeouts.Default));
        simulator.RemoveNetworkNode(9);
        if (hasCallback)
        {
            // The simulated controller rejected the request, so the test knows its callback ID only from the frame.
            var callbackId = simulator.Stick.ReceivedDataFrames.Last(frame => frame.Function == Function).Payload[1];
            simulator.Management.SendCallback(Function, callbackId, 1);
        }
        else
        {
            await simulator.PassAsync(NetworkOperationLimits.FailedNodeRemoval);
        }

        var result = await exception.Operation.Completion.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(expectedOutcome, result.Outcome);
    }

    [Theory]
    [InlineData(0x00, true)]
    [InlineData(0x10, false)]
    public async Task WhenTheStartIsCanceledAfterItWasWritten_ThenOnlyItsResponseDecidesWhetherItRuns(byte response, bool isStarted)
    {
        // Arrange: the response is held back until the start was canceled.
        var simulator = CreateSimulator(SimulatedNodes.Dead(9));
        simulator.Management.FailedRemovalResponse = null;
        await using var controller = await ConnectAsync(simulator);
        using var cancellation = new CancellationTokenSource();
        var start = controller.StartRemoveFailedNodeAsync(9, cancellation.Token);
        await AsyncTestHelpers.WaitUntilAsync(() => simulator.Stick.ReceivedDataFrames.Any(frame => frame.Function == Function));

        // Act
        await cancellation.CancelAsync();
        simulator.Stick.SendFrame(FrameType.Response, Function, response);
        var exception = await Record.ExceptionAsync(() => start.WaitAsync(TestTimeouts.Default));

        // Assert
        if (isStarted)
        {
            var operation = Assert.IsType<ZWaveNetworkOperationException>(exception).Operation;
            simulator.RemoveNetworkNode(9);
            simulator.Management.SendFailedRemovalCallback(1);
            Assert.Equal(ZWaveNetworkOperationOutcome.Removed, (await operation.Completion.WaitAsync(TestTimeouts.Default)).Outcome);
        }
        else
        {
            Assert.IsType<ZWaveControllerException>(exception);
        }
    }

    [Fact]
    public async Task WhenTheStartIsCanceledBeforeItIsWritten_ThenNothingIsRemoved()
    {
        // Arrange: a command in flight right after the check of the failed list.
        var simulator = CreateSimulator(SimulatedNodes.Dead(9));
        var busy = new BusyLine(simulator);
        await using var controller = await ConnectAsync(simulator);
        using var cancellation = new CancellationTokenSource();
        var blocked = busy.BlockAfter(FunctionId.IsFailedNode, controller, 20);
        var start = controller.StartRemoveFailedNodeAsync(9, cancellation.Token);
        var command = await blocked.WaitAsync(TestTimeouts.Default);

        // Act
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => start.WaitAsync(TestTimeouts.Default));
        busy.Release();
        await command.WaitAsync(TestTimeouts.Default);
        await controller.Nodes[20].PingAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.DoesNotContain(simulator.Stick.ReceivedDataFrames, frame => frame.Function == Function);
        Assert.Equal(ZWaveNetworkManagementState.Ready, controller.NetworkManagementState);
    }

    [Fact]
    public async Task WhenTheStartIsCanceled_ThenTheOperationKnowsItBeforeTheDriverCanSkipItsRequest()
    {
        // Arrange
        var simulator = CreateSimulator(SimulatedNodes.Dead(9));
        await using var controller = await ConnectAsync(simulator);
        var operation = new CanceledOperation(controller.Network.Management);

        // Act
        await Assert.ThrowsAsync<OperationCanceledException>(() => operation.StartAsync(operation.Cancellation.Token).WaitAsync(TestTimeouts.Default));

        // Assert
        Assert.True(operation.WasQueuedWhenCanceled);
    }

    [Theory]
    [InlineData(false, typeof(ZWaveConnectionException))]
    [InlineData(true, typeof(ObjectDisposedException))]
    public async Task WhenTheConnectionEndsBeforeTheRemovalIsWritten_ThenTheStartThrowsWhy(bool isDisposed, Type exceptionType)
    {
        // Arrange: a command in flight right after the check of the failed list.
        var simulator = CreateSimulator(SimulatedNodes.Dead(9));
        var busy = new BusyLine(simulator);
        await using var controller = await ConnectAsync(simulator);
        var blocked = busy.BlockAfter(FunctionId.IsFailedNode, controller, 20);
        var start = controller.StartRemoveFailedNodeAsync(9);
        var command = await blocked.WaitAsync(TestTimeouts.Default);

        // Act
        if (isDisposed)
        {
            await controller.DisposeAsync().AsTask().WaitAsync(TestTimeouts.Default);
        }
        else
        {
            simulator.Stick.Disconnect();
        }

        var exception = await Record.ExceptionAsync(() => start.WaitAsync(TestTimeouts.Default));
        await Record.ExceptionAsync(() => command.WaitAsync(TestTimeouts.Default));

        // Assert
        Assert.IsType(exceptionType, exception);
        Assert.DoesNotContain(simulator.Stick.ReceivedDataFrames, frame => frame.Function == Function);
    }

    [Fact]
    public async Task WhenTheConnectionIsLostDuringTheRemoval_ThenTheOutcomeIsUnclear()
    {
        // Arrange
        var simulator = CreateSimulator(SimulatedNodes.Dead(9));
        await using var controller = await ConnectAsync(simulator);
        var operation = await controller.StartRemoveFailedNodeAsync(9).WaitAsync(TestTimeouts.Default);

        // Act
        simulator.RemoveNetworkNode(9);
        simulator.Stick.Disconnect();

        // Assert
        Assert.Equal(
            new ZWaveNetworkOperationResult(ZWaveNetworkOperationOutcome.Unclear, 9, false, true),
            await operation.Completion.WaitAsync(TestTimeouts.Default));
    }

    /// <summary>Cancels its own start once its request could be sent, and takes the request like the driver when it is told.</summary>
    private sealed class CanceledOperation(NetworkManagement management)
        : ZWaveNetworkOperation(management, ZWaveNetworkOperationKind.RemoveFailedNode)
    {
        private readonly TaskCompletionSource<bool> _canceled = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public CancellationTokenSource Cancellation { get; } = new();

        public bool WasQueuedWhenCanceled { get; private set; }

        private protected override void OnStartCanceled() => _canceled.TrySetResult(StartClaim.TryTake());

        private protected override async Task<ZWaveNetworkOperationResult> ExecuteAsync()
        {
            await Cancellation.CancelAsync();
            WasQueuedWhenCanceled = await _canceled.Task;
            RefuseStart(new OperationCanceledException());
            return CreateResult(ZWaveNetworkOperationOutcome.NotRemoved, isStopConfirmed: true);
        }
    }

    private static SimulatedController CreateSimulator(SimulatedNode node)
    {
        var simulator = new SimulatedController(node, SimulatedNodes.BinarySwitch(20));
        simulator.Management.FailedNodeIds.Add(9);
        return simulator;
    }

    private static Task<ZWaveController> ConnectAsync(SimulatedController simulator) =>
        simulator.ConnectAsync(SimulatedOperations.Enabled).WaitAsync(TestTimeouts.Default);
}
