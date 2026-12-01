using System.Collections.Concurrent;
using Namotion.Interceptor.Testing;
using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.Network;
using Namotion.ZWave.SerialApi;
using Namotion.ZWave.Tests.Testing.Simulation;

namespace Namotion.ZWave.Tests.Network;

/// <summary>The protocol of adding a node; <see cref="RemoveNodeTests"/> covers what it shares with removing one.</summary>
public class AddNodeTests
{
    private const byte Function = FunctionId.AddNodeToNetwork;
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(119);

    // Nodes 1 (the controller), 20 and 21 are listening.
    private static readonly TimeSpan ProtocolDoneLimit = TimeSpan.FromMilliseconds(76_000 + 3 * 217);

    [Fact]
    public async Task WhenANodeIsAdded_ThenTheStopWithItsOwnIdIsAnsweredWithTheNodeIdAndAnotherStopFollows()
    {
        // Arrange
        var simulator = CreateSimulator();
        await using var controller = await ConnectAsync(simulator);
        var assigned = new ConcurrentQueue<byte>();

        // Act
        var operation = await controller.StartAddNodeAsync(Window, nodeId =>
        {
            assigned.Enqueue(nodeId);
            return Task.CompletedTask;
        }).WaitAsync(TestTimeouts.Default);
        simulator.Management.SendProgress(SimulatedNetworkManagement.NodeFound);
        await operation.WaitForStepAsync(ZWaveNetworkOperationStep.DeviceFound);
        simulator.Management.SendNodeId(24);
        await operation.WaitForStepAsync(ZWaveNetworkOperationStep.Finishing);
        var stopsBeforeProtocolDone = simulator.GetStops(Function);
        simulator.AddNetworkNode(24);
        simulator.Management.SendProgress(SimulatedNetworkManagement.ProtocolDone);
        var result = await operation.Completion.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(new ZWaveNetworkOperationResult(ZWaveNetworkOperationOutcome.Added, 24, false, true), result);
        Assert.Equal(new byte[] { 24 }, assigned);
        Assert.Empty(stopsBeforeProtocolDone);
        Assert.Equal([simulator.Management.StopCallbackId, 0], simulator.GetStops(Function));
        Assert.Equal(SimulatedControllerMode.Idle, simulator.Management.Mode);
        Assert.Empty(simulator.GetStops(FunctionId.RemoveNodeFromNetwork));
    }

    [Theory]
    [InlineData(24, new byte[] { 20, 21, 24 }, ZWaveNetworkOperationOutcome.Added, true)]
    [InlineData(24, new byte[] { 20, 21 }, ZWaveNetworkOperationOutcome.Unclear, true)]
    [InlineData(24, new byte[] { 20, 24 }, ZWaveNetworkOperationOutcome.Unclear, true)]
    [InlineData(24, new byte[] { 20, 21, 24, 25 }, ZWaveNetworkOperationOutcome.Unclear, true)]
    [InlineData(20, new byte[] { 20, 21 }, ZWaveNetworkOperationOutcome.AlreadyInNetwork, false)]
    [InlineData(20, new byte[] { 20, 21, 24 }, ZWaveNetworkOperationOutcome.Unclear, false)]
    [InlineData(20, new byte[] { 21 }, ZWaveNetworkOperationOutcome.Unclear, false)]
    [InlineData(1, new byte[] { 20, 21 }, ZWaveNetworkOperationOutcome.Unclear, false)]
    public async Task WhenTheControllerFinished_ThenTheNodeListDecidesTheOutcomeAndOnlyAnUnusedIdIsReported(byte nodeId, byte[] nodeIdsAfter, ZWaveNetworkOperationOutcome expectedOutcome, bool isReported)
    {
        // Arrange
        var simulator = CreateSimulator();
        await using var controller = await ConnectAsync(simulator);
        var nodes = controller.Nodes.ToDictionary();
        var assigned = new ConcurrentQueue<byte>();
        var operation = await StartAndAssignAsync(controller, simulator, nodeId, id =>
        {
            assigned.Enqueue(id);
            return Task.CompletedTask;
        });

        // Act
        simulator.SetNetworkNodes(nodeIdsAfter);
        simulator.Management.SendProgress(SimulatedNetworkManagement.ProtocolDone);
        var result = await operation.Completion.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(new ZWaveNetworkOperationResult(expectedOutcome, nodeId, false, true), result);
        await AsyncTestHelpers.WaitUntilAsync(() => assigned.Count == (isReported ? 1 : 0));
        Assert.All(nodes, entry => Assert.Same(entry.Value, controller.Nodes[entry.Key]));
    }

    [Fact]
    public async Task WhenAControllerIsAdded_ThenTheResultSaysSoAndTheLimitGrowsWithEveryListedNode()
    {
        // Arrange: node 25 has no protocol info.
        var simulator = CreateSimulator();
        simulator.AddNetworkNode(25);
        await using var controller = await ConnectAsync(simulator);
        var operation = await controller.StartAddNodeAsync(Window, onNodeIdAssigned: null).WaitAsync(TestTimeouts.Default);
        simulator.Management.SendProgress(SimulatedNetworkManagement.NodeFound);
        simulator.Management.SendNodeId(24, isController: true);

        // Act
        await simulator.Time.WaitForTimerAsync(ProtocolDoneLimit + TimeSpan.FromMilliseconds(4 * 732));
        simulator.AddNetworkNode(24);
        simulator.Management.SendProgress(SimulatedNetworkManagement.ProtocolDone);
        var result = await operation.Completion.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(new ZWaveNetworkOperationResult(ZWaveNetworkOperationOutcome.Added, 24, true, true), result);
    }

    [Theory]
    [InlineData(new byte[] { 24, 3, 0x04, 0x10, 0x01 })]
    [InlineData(new byte[] { 24, 9, 0x04, 0x10, 0x01, 0x25 })]
    [InlineData(new byte[] { 0, 4, 0x04, 0x10, 0x01, 0x25 })]
    [InlineData(new byte[] { 233, 4, 0x04, 0x10, 0x01, 0x25 })]
    public async Task WhenTheAssignedIdIsInvalid_ThenTheControllerIsStoppedAndNothingIsReported(byte[] data)
    {
        // Arrange
        var simulator = CreateSimulator();
        await using var controller = await ConnectAsync(simulator);
        var isReported = false;
        var operation = await controller.StartAddNodeAsync(Window, _ =>
        {
            isReported = true;
            return Task.CompletedTask;
        }).WaitAsync(TestTimeouts.Default);

        // Act
        simulator.Management.SendProgress(SimulatedNetworkManagement.NodeFound);
        simulator.Management.SendProgress(SimulatedNetworkManagement.EndNode, data);
        var result = await operation.Completion.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(new ZWaveNetworkOperationResult(ZWaveNetworkOperationOutcome.Unclear, null, false, true), result);
        Assert.False(isReported);
        Assert.Equal(new byte[] { 0 }, simulator.GetStops(Function));
    }

    [Theory]
    [InlineData("found")]
    [InlineData("assigned")]
    [InlineData("stopped")]
    public async Task WhenTheDeviceDoesNotProgressInTime_ThenTheControllerIsStoppedAndTheOutcomeIsUnclear(string step)
    {
        // Arrange: the device is added, but the callbacks don't prove it.
        var simulator = CreateSimulator();
        simulator.Management.StopAnswer = null;
        await using var controller = await ConnectAsync(simulator);
        var operation = await controller.StartAddNodeAsync(Window, onNodeIdAssigned: null).WaitAsync(TestTimeouts.Default);
        var answerTimers = simulator.Time.Timers.Count(timer => timer.DueTime == NetworkOperationLimits.StopAnswer);
        simulator.Management.SendProgress(SimulatedNetworkManagement.NodeFound);
        simulator.AddNetworkNode(24);

        // Act
        switch (step)
        {
            case "found":
                // The cleanup starts a timer with the same limit only later.
                await simulator.PassAsync(NetworkOperationLimits.AssignedId);
                break;
            case "assigned":
                simulator.Management.SendNodeId(24);
                await simulator.PassAsync(ProtocolDoneLimit);
                break;
            default:
                simulator.Management.SendNodeId(24);
                simulator.Management.SendProgress(SimulatedNetworkManagement.ProtocolDone);
                await simulator.PassAsync(NetworkOperationLimits.StopAnswer, answerTimers + 1);
                break;
        }

        var result = await operation.Completion.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(ZWaveNetworkOperationOutcome.Unclear, result.Outcome);
        Assert.Equal(SimulatedControllerMode.Idle, simulator.Management.Mode);
        Assert.Equal(0, simulator.GetStops(Function)[^1]);
    }

    [Theory]
    [InlineData("found", SimulatedNetworkManagement.Failed)]
    [InlineData("found", SimulatedNetworkManagement.ProtocolDone)]
    [InlineData("found", SimulatedNetworkManagement.Done)]
    [InlineData("assigned", SimulatedNetworkManagement.Failed)]
    [InlineData("assigned", SimulatedNetworkManagement.Done)]
    [InlineData("assigned", SimulatedNetworkManagement.NodeFound + 0x20)]
    public async Task WhenAFailureOrAnUnexpectedCallbackArrives_ThenTheControllerIsStoppedAndTheOutcomeIsUnclear(string step, byte status)
    {
        // Arrange
        var simulator = CreateSimulator();
        await using var controller = await ConnectAsync(simulator);
        var operation = await controller.StartAddNodeAsync(Window, onNodeIdAssigned: null).WaitAsync(TestTimeouts.Default);
        simulator.Management.SendProgress(SimulatedNetworkManagement.NodeFound);
        if (step == "assigned")
        {
            simulator.Management.SendNodeId(24);
        }

        // Act
        simulator.AddNetworkNode(24);
        simulator.Management.SendProgress(status);
        var result = await operation.Completion.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(ZWaveNetworkOperationOutcome.Unclear, result.Outcome);
        Assert.Equal(new byte[] { 0 }, simulator.GetStops(Function));
        Assert.Equal(SimulatedControllerMode.Idle, simulator.Management.Mode);
    }

    [Theory]
    [InlineData(SimulatedNetworkManagement.Done, 24, true, ZWaveNetworkOperationOutcome.Added)]
    [InlineData(SimulatedNetworkManagement.Done, 25, true, ZWaveNetworkOperationOutcome.Unclear)]
    [InlineData(SimulatedNetworkManagement.Done, 0, true, ZWaveNetworkOperationOutcome.Unclear)]
    [InlineData(SimulatedNetworkManagement.Failed, 24, true, ZWaveNetworkOperationOutcome.Unclear)]
    [InlineData(SimulatedNetworkManagement.Failed, 24, false, ZWaveNetworkOperationOutcome.Unclear)]
    public async Task WhenTheControllerAnswersTheStop_ThenOnlyDoneWithTheAssignedIdFinishesTheAdd(byte status, byte nodeId, bool hasStopId, ZWaveNetworkOperationOutcome expectedOutcome)
    {
        // Arrange
        var simulator = CreateSimulator();
        simulator.Management.StopAnswer = null;
        await using var controller = await ConnectAsync(simulator);
        var operation = await StartAndAssignAsync(controller, simulator, 24);
        simulator.AddNetworkNode(24);
        simulator.Management.SendProgress(SimulatedNetworkManagement.ProtocolDone);
        await simulator.WaitForStopAsync(Function);

        // Act: DONE with the ID of the start never answers the STOP.
        simulator.Management.SendProgress(SimulatedNetworkManagement.Done, 24);
        var callbackId = hasStopId ? simulator.Management.StopCallbackId : simulator.Management.StartCallbackId;
        simulator.Management.SendCallback(Function, callbackId, status, nodeId);
        var result = await operation.Completion.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(expectedOutcome, result.Outcome);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenADeviceIsFoundAfterTheStopWasSent_ThenItIsAddedWithAnotherStop(bool hasStopId)
    {
        // Arrange: the progress can have the ID of the start or of the STOP.
        var simulator = CreateSimulator();
        simulator.Management.StopAnswer = null;
        simulator.Management.StopEndsMode = false;
        await using var controller = await ConnectAsync(simulator);
        var operation = await controller.StartAddNodeAsync(Window, onNodeIdAssigned: null).WaitAsync(TestTimeouts.Default);
        operation.RequestStop();
        await simulator.WaitForStopAsync(Function);
        var firstStopId = simulator.Management.StopCallbackId;
        var progressId = hasStopId ? firstStopId : simulator.Management.StartCallbackId;

        // Act: a node report without NODE_FOUND also says that a device was found.
        simulator.Management.SendCallback(Function, progressId, SimulatedNetworkManagement.EndNode, 24, 4, 0x04, 0x10, 0x01, 0x25);
        await AsyncTestHelpers.WaitUntilAsync(() => operation.NodeId == 24);
        simulator.Management.SendCallback(Function, firstStopId, SimulatedNetworkManagement.Done, 24);
        simulator.Management.StopEndsMode = true;
        simulator.AddNetworkNode(24);
        simulator.Management.SendCallback(Function, progressId, SimulatedNetworkManagement.ProtocolDone);
        await simulator.WaitForStopAsync(Function, count: 2);
        var stepAfterTheFirstAnswer = operation.Step;
        simulator.Management.SendCallback(Function, simulator.Management.StopCallbackId, SimulatedNetworkManagement.Done, 24);
        var result = await operation.Completion.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(ZWaveNetworkOperationStep.Finishing, stepAfterTheFirstAnswer);
        Assert.True(operation.IsDeviceFound);
        Assert.Equal(ZWaveNetworkOperationOutcome.Added, result.Outcome);
        Assert.Equal(SimulatedControllerMode.Idle, simulator.Management.Mode);
    }

    [Fact]
    public async Task WhenTheStopIsAnsweredButADeviceIsFoundAfterwards_ThenTheOutcomeIsUnclear()
    {
        // Arrange: the final STOP is held back by another command.
        var simulator = CreateSimulator();
        var busy = new BusyLine(simulator);
        simulator.Management.StopAnswer = null;
        await using var controller = await ConnectAsync(simulator);
        var operation = await controller.StartAddNodeAsync(Window, onNodeIdAssigned: null).WaitAsync(TestTimeouts.Default);
        operation.RequestStop();
        await simulator.WaitForStopAsync(Function);
        var command = busy.Block(controller, 21);

        // Act
        simulator.Management.SendCallback(Function, simulator.Management.StopCallbackId, SimulatedNetworkManagement.Done);
        await operation.WaitForStepAsync(ZWaveNetworkOperationStep.CleaningUp);
        simulator.Management.SendProgress(SimulatedNetworkManagement.NodeFound);
        busy.Release();
        await command.WaitAsync(TestTimeouts.Default);
        var result = await operation.Completion.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(ZWaveNetworkOperationOutcome.Unclear, result.Outcome);
    }

    [Fact]
    public async Task WhenADeviceIsFoundBeforeTheLastListIsReadButHandledLater_ThenTheOutcomeIsStillUnclear()
    {
        // Arrange: a report blocks the dispatch loop during the final STOP, and NODE_FOUND follows it.
        var simulator = CreateSimulator();
        await using var controller = await ConnectAsync(simulator);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        controller.CommandReceived += (_, _) => release.Task.Wait(TestTimeouts.Default);
        var operation = await controller.StartAddNodeAsync(Window, onNodeIdAssigned: null).WaitAsync(TestTimeouts.Default);
        simulator.Stick.AcknowledgementHandler = request =>
        {
            if (request.Function == Function && request.Payload is [0xC5, 0])
            {
                simulator.SendCommand(20, new BasicReport { CurrentValue = 0 });
                simulator.Management.SendProgress(SimulatedNetworkManagement.NodeFound);
            }

            return null;
        };

        // Act: the request is answered after the list.
        operation.RequestStop();
        await AsyncTestHelpers.WaitUntilAsync(() => simulator.Stick.ReceivedDataFrames.Count(frame => frame.Function == FunctionId.GetSerialApiInitData) == 3);
        await controller.Network.Driver.SendRequestAsync(FunctionId.GetControllerCapabilities, default, CancellationToken.None).WaitAsync(TestTimeouts.Default);
        var exception = await Record.ExceptionAsync(() => operation.Completion.WaitAsync(TimeSpan.FromMilliseconds(200)));
        release.SetResult();

        // Assert
        Assert.IsType<TimeoutException>(exception);
        Assert.Equal(ZWaveNetworkOperationOutcome.Unclear, (await operation.Completion.WaitAsync(TestTimeouts.Default)).Outcome);
    }

    [Fact]
    public async Task WhenNoDeviceIsFound_ThenNothingIsReportedAndNothingChanged()
    {
        // Arrange
        var simulator = CreateSimulator();
        await using var controller = await ConnectAsync(simulator);
        var isReported = false;
        var operation = await controller.StartAddNodeAsync(Window, _ =>
        {
            isReported = true;
            return Task.CompletedTask;
        }).WaitAsync(TestTimeouts.Default);

        // Act
        await simulator.PassAsync(Window);
        var result = await operation.Completion.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(ZWaveNetworkOperationOutcome.NoDevice, result.Outcome);
        Assert.False(isReported);
    }

    [Theory]
    [InlineData(24, ZWaveNetworkOperationOutcome.Added, true)]
    [InlineData(25, ZWaveNetworkOperationOutcome.AlreadyInNetwork, false)]
    public async Task WhenTheControllerListsANodeWithoutProtocolInfo_ThenOnlyItsIdIsInUse(byte nodeId, ZWaveNetworkOperationOutcome expectedOutcome, bool isReported)
    {
        // Arrange
        var simulator = CreateSimulator();
        simulator.AddNetworkNode(25);
        await using var controller = await ConnectAsync(simulator);
        var assigned = new ConcurrentQueue<byte>();
        var operation = await StartAndAssignAsync(controller, simulator, nodeId, id =>
        {
            assigned.Enqueue(id);
            return Task.CompletedTask;
        });

        // Act
        simulator.AddNetworkNode(nodeId);
        simulator.Management.SendProgress(SimulatedNetworkManagement.ProtocolDone);
        var result = await operation.Completion.WaitAsync(TestTimeouts.Default);
        var next = await controller.StartAddNodeAsync(Window, onNodeIdAssigned: null).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(new ZWaveNetworkOperationResult(expectedOutcome, nodeId, false, true), result);
        Assert.Equal(isReported ? 1 : 0, assigned.Count);
        Assert.False(controller.Nodes.ContainsKey(25));
        Assert.Equal(ZWaveNetworkOperationStep.WaitingForDevice, next.Step);
    }

    private static SimulatedController CreateSimulator()
    {
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20), SimulatedNodes.BinarySwitch(21), SimulatedNodes.BinarySwitch(24));
        simulator.SetNetworkNodes(20, 21);
        return simulator;
    }

    private static Task<ZWaveController> ConnectAsync(SimulatedController simulator) =>
        simulator.ConnectAsync(SimulatedOperations.Enabled).WaitAsync(TestTimeouts.Default);

    private static async Task<ZWaveNetworkOperation> StartAndAssignAsync(ZWaveController controller, SimulatedController simulator, byte nodeId, Func<byte, Task>? onNodeIdAssigned = null)
    {
        var operation = await controller.StartAddNodeAsync(Window, onNodeIdAssigned).WaitAsync(TestTimeouts.Default);
        simulator.Management.SendProgress(SimulatedNetworkManagement.NodeFound);
        simulator.Management.SendNodeId(nodeId);
        await operation.WaitForStepAsync(ZWaveNetworkOperationStep.Finishing);
        return operation;
    }
}
