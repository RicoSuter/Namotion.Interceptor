using System.Collections.Concurrent;
using Namotion.Interceptor.Testing;
using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.Network;
using Namotion.ZWave.SerialApi;
using Namotion.ZWave.Tests.Testing.Simulation;

namespace Namotion.ZWave.Tests.Network;

/// <summary>What happens to an added node in the running connection.</summary>
public class AddedNodeTests
{
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(59);
    private static readonly TimeSpan SendToSleepDelay = TimeSpan.FromMilliseconds(250);

    // A response timeout that differs from the limit of the caller's work, so that a timer wait finds its timer.
    private static readonly ZWaveControllerOptions Options = SimulatedOperations.Enabled with { ResponseTimeout = TimeSpan.FromSeconds(9) };

    [Fact]
    public async Task WhenAListeningNodeIsAdded_ThenItIsPublishedAliveBeforeItsFirstEventAndInterviewed()
    {
        // Arrange: the node is not active by the options.
        var simulator = CreateSimulator(SimulatedNodes.BinarySwitch(24));
        await using var controller = await ConnectAsync(simulator, Options with { ActiveNodeIds = new HashSet<byte> { 20 } });
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].InterviewOutcome == ZWaveInterviewOutcome.Complete);
        var nodesBefore = controller.Nodes;
        var existing = nodesBefore[20];
        var events = new ConcurrentQueue<string>();
        controller.NodeAdded += (_, args) =>
        {
            events.Enqueue($"Added {args.Node.Id} {args.Node.Status} {ReferenceEquals(controller.Nodes[24], args.Node)} {simulator.Nodes[24].Received.Count}");

            // A report that arrives during the handler is handled after it, and a supervised one is answered.
            simulator.SendCommand(24, new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.On }, supervisionSessionId: 5);
        };
        controller.InterviewOutcomeChanged += (_, args) => events.Enqueue($"{args.Node.Id} {args.Outcome}");
        controller.CommandReceived += (_, args) =>
        {
            if (args.Received.Command is SwitchBinaryReport { CurrentValue: SwitchBinaryCurrentValue.On })
            {
                events.Enqueue($"{args.Node.Id} On");
            }
        };

        // Act
        var result = await AddAsync(controller, simulator);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[24].InterviewOutcome == ZWaveInterviewOutcome.Complete);
        await AsyncTestHelpers.WaitUntilAsync(() => simulator.Nodes[24].Received.Any(item => item.Command is SupervisionReport { SessionId: 5 }));

        // Assert
        Assert.Equal(ZWaveNetworkOperationOutcome.Added, result.Outcome);
        Assert.Equal(["Added 24 Alive True 0", "24 InProgress", "24 On", "24 Complete"], events);
        Assert.Equal("ZW090", controller.Nodes[24].DeviceDescription?.Label);
        Assert.Same(existing, controller.Nodes[20]);
        Assert.DoesNotContain((byte)24, nodesBefore.Keys);
        Assert.Equal(new byte[] { 1, 20, 24 }, controller.Nodes.Keys.Order());
    }

    [Fact]
    public async Task WhenTheInterviewWasNotStarted_ThenTheNodeIsPublishedAndInterviewedOnlyOnceItStarts()
    {
        // Arrange
        var simulator = CreateSimulator(SimulatedNodes.BinarySwitch(24));
        await using var controller = await ConnectAsync(simulator);

        // Act
        await AddAsync(controller, simulator);
        await controller.Network.InvokeAsync(() => { }).WaitAsync(TestTimeouts.Default);
        var outcome = controller.Nodes[24].InterviewOutcome;
        controller.StartInterview();

        // Assert
        Assert.Equal(ZWaveInterviewOutcome.NotStarted, outcome);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[24].InterviewOutcome == ZWaveInterviewOutcome.Complete);
    }

    [Fact]
    public async Task WhenASleepingNodeIsAdded_ThenItIsAwakeAndItsInterviewKeepsItAwakeBeforeItsQueueStarts()
    {
        // Arrange: the handler runs in the work item that publishes the node.
        var simulator = CreateSimulator(SimulatedNodes.SleepingSensor(24));
        simulator.Nodes[24].IsAwake = true;
        await using var controller = await ConnectAsync(simulator);
        controller.StartInterview();
        var statuses = new ConcurrentQueue<(ZWaveNodeStatus Status, int KeepAwakeCount, bool IsQueueStarted)>();
        controller.NodeAdded += (_, args) => Record(args.Node);
        controller.InterviewOutcomeChanged += (_, args) =>
        {
            if (args is { Node.Id: 24, Outcome: ZWaveInterviewOutcome.InProgress })
            {
                Record(args.Node);
            }
        };

        // Act
        await AddAsync(controller, simulator);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[24].State.IsDynamicRefreshDone);
        var isSentToSleepDuringTheInterview = simulator.Nodes[24].Received.Any(item => item.Command is WakeUpNoMoreInformation);
        await simulator.PassAsync(SendToSleepDelay);

        // Assert
        Assert.Equal([(ZWaveNodeStatus.Awake, 0, false), (ZWaveNodeStatus.Awake, 1, false)], statuses);
        Assert.False(isSentToSleepDuringTheInterview);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[24].Status == ZWaveNodeStatus.Asleep);
        Assert.Equal(ZWaveInterviewOutcome.Complete, controller.Nodes[24].InterviewOutcome);
        Assert.Equal(0, controller.Nodes[24].State.KeepAwakeCount);

        void Record(ZWaveNode node) => statuses.Enqueue((node.Status, node.State.KeepAwakeCount, node.SendQueue.Completion.Status != TaskStatus.RanToCompletion));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenTheReturnRouteOfASleepingNodeIsSet_ThenTheNodeIsKeptAwakeUntilItsInterviewStarts(bool startsAnotherOperation)
    {
        // Arrange: each request of the return route waits for its callback.
        var simulator = CreateSimulator(SimulatedNodes.SleepingSensor(24));
        simulator.Nodes[24].IsAwake = true;
        simulator.Management.ReturnRouteStatus = null;
        await using var controller = await ConnectAsync(simulator);
        controller.StartInterview();

        // Act
        await AddAsync(controller, simulator);
        var delete = await WaitForRequestAsync(FunctionId.DeleteSucReturnRoute);
        var countWhileDeleting = controller.Nodes[24].State.KeepAwakeCount;
        simulator.Stick.SendFrame(FrameType.Request, delete.Function, delete.Payload[1], 0);
        var assign = await WaitForRequestAsync(FunctionId.AssignSucReturnRoute);
        var countWhileAssigning = controller.Nodes[24].State.KeepAwakeCount;

        // Another operation holds back the interview before the return route is set.
        var starting = startsAnotherOperation ? controller.StartRemoveNodeAsync(Window) : null;
        simulator.Stick.SendFrame(FrameType.Request, assign.Function, assign.Payload[1], 0);
        var wasReleased = false;
        if (starting is not null)
        {
            var operation = await starting.WaitAsync(TestTimeouts.Default);
            wasReleased = await Record.ExceptionAsync(() =>
                AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[24].State.KeepAwakeCount == 0, TimeSpan.FromMilliseconds(300))) is null;
            operation.RequestStop();
            await operation.Completion.WaitAsync(TestTimeouts.Default);
        }

        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[24].InterviewOutcome == ZWaveInterviewOutcome.Complete);

        // Assert
        Assert.Equal((1, 1), (countWhileDeleting, countWhileAssigning));
        Assert.False(wasReleased);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[24].State.KeepAwakeCount == 0);

        async Task<DataFrame> WaitForRequestAsync(byte function)
        {
            await AsyncTestHelpers.WaitUntilAsync(() => simulator.Stick.ReceivedDataFrames.Any(frame => frame.Function == function));
            return simulator.Stick.ReceivedDataFrames.First(frame => frame.Function == function);
        }
    }

    [Fact]
    public async Task WhenTheNodeAddedHandlerStartsTheInterview_ThenTheNodeIsSetUpOnce()
    {
        // Arrange
        var simulator = CreateSimulator(SimulatedNodes.BinarySwitch(24));
        await using var controller = await ConnectAsync(simulator);
        controller.NodeAdded += (_, _) => controller.StartInterview();

        // Act
        await AddAsync(controller, simulator);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes.Values.All(node => node.Id == controller.OwnNodeId || node.State.IsDynamicRefreshDone));

        // Assert
        Assert.Single(simulator.Stick.ReceivedDataFrames, frame => frame.Function == FunctionId.DeleteSucReturnRoute);
        Assert.Single(simulator.Stick.ReceivedDataFrames, frame => frame.Function == FunctionId.RequestNodeInfo && frame.Payload[0] == 24);
    }

    [Fact]
    public async Task WhenAnAddedNodeFellAsleep_ThenItsInterviewContinuesAtItsNextWakeUp()
    {
        // Arrange
        var simulator = CreateSimulator(SimulatedNodes.SleepingSensor(24));
        await using var controller = await ConnectAsync(simulator);
        controller.StartInterview();

        // Act
        var result = await AddAsync(controller, simulator);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[24].InterviewOutcome == ZWaveInterviewOutcome.WaitingForNode);
        var status = controller.Nodes[24].Status;
        simulator.WakeUp(24);

        // Assert
        Assert.Equal(ZWaveNetworkOperationOutcome.Added, result.Outcome);
        Assert.Equal(ZWaveNodeStatus.Asleep, status);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[24].InterviewOutcome == ZWaveInterviewOutcome.Complete);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenTheAssignedIdIsHandledSlowly_ThenTheOtherCallbacksAreNotHeldUpAndTheNodeIsPublishedAfterwards(bool isBlocking)
    {
        // Arrange
        var simulator = CreateSimulator(SimulatedNodes.BinarySwitch(24));
        await using var controller = await ConnectAsync(simulator);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        // Act
        var operation = await controller.StartAddNodeAsync(Window, async _ =>
        {
            if (isBlocking)
            {
                gate.Task.Wait(Timeout.Infinite);
            }

            await gate.Task;
        }).WaitAsync(TestTimeouts.Default);
        var timers = CountCallbackTimers(simulator);
        simulator.FinishAdd(24);
        bool isPublishedBefore;
        try
        {
            await simulator.Time.WaitForTimerAsync(NetworkOperationLimits.NodeIdAssignedCallback, timers + 1);
            isPublishedBefore = controller.Nodes.ContainsKey(24);
        }
        finally
        {
            gate.SetResult();
        }

        var result = await operation.Completion.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.False(isPublishedBefore);
        Assert.Equal(ZWaveNetworkOperationOutcome.Added, result.Outcome);
        Assert.True(controller.Nodes.ContainsKey(24));
    }

    [Theory]
    [InlineData("throws")]
    [InlineData("throws synchronously")]
    [InlineData("hangs")]
    [InlineData("blocks")]
    public async Task WhenTheAssignedIdIsNotHandled_ThenTheNodeIsNotPublishedAndTheOutcomeIsUnclear(string failure)
    {
        // Arrange
        var simulator = CreateSimulator(SimulatedNodes.BinarySwitch(24));
        await using var controller = await ConnectAsync(simulator);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var isAdded = false;
        controller.NodeAdded += (_, _) => isAdded = true;

        // Act
        var operation = await controller.StartAddNodeAsync(Window, _ =>
        {
            if (failure == "blocks")
            {
                gate.Task.Wait(TestTimeouts.Default);
            }

            return failure switch
            {
                "throws" => Task.FromException(new InvalidOperationException("The caller failed.")),
                "throws synchronously" => throw new InvalidOperationException("The caller failed."),
                _ => gate.Task
            };
        }).WaitAsync(TestTimeouts.Default);
        var timers = CountCallbackTimers(simulator);
        simulator.FinishAdd(24);
        if (failure is "hangs" or "blocks")
        {
            await simulator.PassAsync(NetworkOperationLimits.NodeIdAssignedCallback, timers + 1);
        }

        var result = await operation.Completion.WaitAsync(TestTimeouts.Default);
        gate.SetResult();

        // Assert
        Assert.Equal(new ZWaveNetworkOperationResult(ZWaveNetworkOperationOutcome.Unclear, 24, false, true), result);
        Assert.False(controller.Nodes.ContainsKey(24));
        Assert.False(isAdded);
    }

    [Theory]
    [InlineData(2, ZWaveNetworkOperationOutcome.Added)]
    [InlineData(3, ZWaveNetworkOperationOutcome.Unclear)]
    public async Task WhenTheProtocolInfoCannotBeRead_ThenItIsReadUpToThreeTimes(int failures, ZWaveNetworkOperationOutcome expectedOutcome)
    {
        // Arrange: an invalid response, then responses for an unknown node.
        var simulator = CreateSimulator(SimulatedNodes.BinarySwitch(24));
        await using var controller = await ConnectAsync(simulator);
        var handler = simulator.Stick.RequestHandler!;
        var reads = 0;
        simulator.Stick.RequestHandler = request =>
        {
            if (request.Function != FunctionId.GetNodeProtocolInfo || ++reads > failures)
            {
                return handler(request);
            }

            byte[] response = reads == 1 ? [0x00] : [0, 0, 0, 0, 0, 0];
            return [FrameEncoder.Encode(FrameType.Response, FunctionId.GetNodeProtocolInfo, response)];
        };

        // Act
        var result = await AddAsync(controller, simulator);

        // Assert
        Assert.Equal(expectedOutcome, result.Outcome);
        Assert.Equal(3, reads);
        Assert.Equal(expectedOutcome == ZWaveNetworkOperationOutcome.Added, controller.Nodes.ContainsKey(24));
    }

    [Fact]
    public async Task WhenTheInterviewStartsWhileANodeIsPublished_ThenItIsInterviewedOnce()
    {
        for (var round = 0; round < 20; round++)
        {
            // Arrange
            var simulator = CreateSimulator(SimulatedNodes.BinarySwitch(24));
            await using var controller = await ConnectAsync(simulator);
            var publishing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            controller.NodeAdded += (_, _) => publishing.SetResult();
            var start = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() =>
            {
                publishing.Task.Wait(TestTimeouts.Default);
                controller.StartInterview();
            });

            // Act
            await AddAsync(controller, simulator);
            await start.WaitAsync(TestTimeouts.Default);
            await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[24].State.IsDynamicRefreshDone);

            // Assert
            Assert.Single(simulator.Nodes[24].Received, item => item.Command is ManufacturerSpecificGet);
        }
    }

    private static SimulatedController CreateSimulator(SimulatedNode node)
    {
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20), node);
        simulator.SetNetworkNodes(20);
        return simulator;
    }

    private static Task<ZWaveController> ConnectAsync(SimulatedController simulator, ZWaveControllerOptions? options = null) =>
        simulator.ConnectAsync(options ?? Options).WaitAsync(TestTimeouts.Default);

    // Counted after the start, as its wait for LEARN_READY can have started a timer with the same time.
    private static int CountCallbackTimers(SimulatedController simulator) =>
        simulator.Time.Timers.Count(timer => timer.DueTime == NetworkOperationLimits.NodeIdAssignedCallback);

    private static async Task<ZWaveNetworkOperationResult> AddAsync(ZWaveController controller, SimulatedController simulator)
    {
        var operation = await controller.StartAddNodeAsync(Window, onNodeIdAssigned: null).WaitAsync(TestTimeouts.Default);
        simulator.FinishAdd(24);
        return await operation.Completion.WaitAsync(TestTimeouts.Default);
    }
}
