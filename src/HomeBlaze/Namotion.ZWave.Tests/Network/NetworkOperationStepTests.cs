using Namotion.Interceptor.Testing;
using Namotion.ZWave.Network;
using Namotion.ZWave.SerialApi;
using Namotion.ZWave.Tests.Testing;
using Namotion.ZWave.Tests.Testing.Simulation;

namespace Namotion.ZWave.Tests.Network;

/// <summary>
/// Ends adding and removing at each step in different ways. However they end, the controller waits for no device once the
/// next connection confirmed STOP.
/// </summary>
public class NetworkOperationStepTests
{
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(59);
    private static readonly TimeSpan RetransmissionDelay = TimeSpan.FromMilliseconds(100);

    public static TheoryData<byte, string> Steps
    {
        get
        {
            var steps = new TheoryData<byte, string>();
            foreach (var step in new[] { "start", "window", "stop", "found", "reported", "error", "cleanup" })
            {
                steps.Add(FunctionId.AddNodeToNetwork, step);
                steps.Add(FunctionId.RemoveNodeFromNetwork, step);
            }

            steps.Add(FunctionId.AddNodeToNetwork, "protocol done");
            return steps;
        }
    }

    // The end of the window is no error. A missing answer to a STOP that was already sent has other tests.
    public static IEnumerable<object[]> Errors =>
        from function in new[] { FunctionId.AddNodeToNetwork, FunctionId.RemoveNodeFromNetwork }
        from step in new[] { "window", "stop", "found", "crossed", "reported", "protocol done" }
        where step != "protocol done" || function == FunctionId.AddNodeToNetwork
        from error in new[] { "failed", "unexpected", "limit" }
        where error != "limit" || step is "found" or "crossed" or "reported"
        select new object[] { function, step, error };

    [Theory]
    [MemberData(nameof(Errors))]
    public async Task WhenAnOperationCannotContinueOnceTheControllerWasReady_ThenOneStopMustBeAnsweredBeforeTheCleanupAndTheOutcomeIsUnclear(byte function, string step, string error)
    {
        // Arrange
        var simulator = CreateSimulator(step);
        await using var controller = await ConnectAsync(simulator);
        var operation = (await ReachAsync(simulator, StartAsync(controller, function), function, step))!;

        // Act: only the STOP of this device or the end of the window is not sent again.
        switch (error)
        {
            case "failed":
                simulator.Management.SendProgress(SimulatedNetworkManagement.Failed);
                break;
            case "unexpected":
                simulator.Management.SendProgress(0x23);
                break;
            default:
                await PassLimitAsync(simulator, function, step);
                break;
        }

        await simulator.WaitForStopAsync(function, step == "crossed" ? 2 : 1);
        var stops = simulator.GetStops(function);
        var stopId = simulator.Management.StopCallbackId;
        foreach (var earlierStopId in stops[..^1])
        {
            simulator.Management.SendCallback(function, earlierStopId, SimulatedNetworkManagement.Done);
        }

        // The list confirms the add, so that only the error prevents Added.
        if (step == "protocol done")
        {
            simulator.AddNetworkNode(24);
        }

        // The device first, so that no earlier error can hide that it would be followed.
        simulator.Management.SendCallback(function, stopId, SimulatedNetworkManagement.NodeFound);
        simulator.Management.SendCallback(function, stopId, SimulatedNetworkManagement.LearnReady);
        simulator.Management.SendCallback(function, stopId, SimulatedNetworkManagement.EndNode, 24, 4, 0x04, 0x10, 0x01, 0x25);
        simulator.Management.SendProgress(SimulatedNetworkManagement.ProtocolDone, 24);
        simulator.Management.SendProgress(SimulatedNetworkManagement.Done, 24);
        var exception = await Record.ExceptionAsync(() => operation.Completion.WaitAsync(TimeSpan.FromMilliseconds(100)));
        var stopsBeforeTheAnswer = simulator.GetStops(function);
        var listsBeforeTheAnswer = CountNodeLists(simulator);
        var stepBeforeTheAnswer = operation.Step;
        simulator.Management.SendCallback(function, stopId, GetAnswer(function, error), 24);
        var result = await operation.Completion.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.IsType<TimeoutException>(exception);
        Assert.Equal((ZWaveNetworkOperationStep.Finishing, null), (stepBeforeTheAnswer, operation.Deadline));
        Assert.Equal(ZWaveNetworkOperationOutcome.Unclear, result.Outcome);
        Assert.Equal(step is not ("window" or "stop"), operation.IsDeviceFound);
        Assert.Equal(stops, stopsBeforeTheAnswer);
        Assert.Equal([.. stops, 0], simulator.GetStops(function));
        Assert.Equal((2, 3), (listsBeforeTheAnswer, CountNodeLists(simulator)));
    }

    [Theory]
    [MemberData(nameof(Steps))]
    public async Task WhenDisposed_ThenTheOperationEndsUnclearAndTheControllerIsStopped(byte function, string step)
    {
        // Arrange
        var simulator = CreateSimulator(step);
        var controller = await ConnectAsync(simulator);
        var start = StartAsync(controller, function);
        var operation = await ReachAsync(simulator, start, function, step);

        // Act
        simulator.Management.StopEndsMode = true;
        var disposal = controller.DisposeAsync().AsTask();
        if (step == "cleanup")
        {
            await simulator.PassAsync(RetransmissionDelay);
        }

        await disposal.WaitAsync(TestTimeouts.Default);
        var result = await GetResultAsync(start, operation);

        // Assert
        Assert.Equal(ZWaveNetworkOperationOutcome.Unclear, result.Outcome);
        Assert.True(result.IsStopConfirmed);
        Assert.Equal(SimulatedControllerMode.Idle, simulator.Management.Mode);
        Assert.Equal(0, simulator.GetStops(function)[^1]);
        Assert.True(simulator.Time.Elapsed < NetworkOperationLimits.StopOnDisposal);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => StartAsync(controller, function));
        await AssertNextConnectionIsReadyAsync(simulator);
    }

    [Theory]
    [MemberData(nameof(Steps))]
    public async Task WhenTheConnectionIsLost_ThenTheOperationEndsUnclearAndTheNextConnectionStopsTheController(byte function, string step)
    {
        // Arrange
        var simulator = CreateSimulator(step);
        ZWaveNetworkOperationResult result;
        await using (var controller = await ConnectAsync(simulator))
        {
            var start = StartAsync(controller, function);
            var operation = await ReachAsync(simulator, start, function, step);

            // Act
            simulator.Stick.Disconnect();
            await Assert.ThrowsAsync<ZWaveConnectionException>(() => controller.Completion.WaitAsync(TestTimeouts.Default));
            result = await GetResultAsync(start, operation);
            Assert.Equal(ZWaveNetworkManagementState.Blocked, controller.NetworkManagementState);
        }

        var modeAfterTheLoss = simulator.Management.Mode;

        // Assert
        Assert.Equal(ZWaveNetworkOperationOutcome.Unclear, result.Outcome);
        Assert.False(result.IsStopConfirmed);
        Assert.NotEqual(SimulatedControllerMode.Idle, modeAfterTheLoss);
        await AssertNextConnectionIsReadyAsync(simulator);
    }

    [Theory]
    [MemberData(nameof(Steps))]
    public async Task WhenAStopIsRequestedAndTheControllerThenFails_ThenTheOperationEndsAndTheControllerIsStopped(byte function, string step)
    {
        // Arrange
        var simulator = CreateSimulator(step);
        using var cancellation = new CancellationTokenSource();
        await using var controller = await ConnectAsync(simulator);
        var start = StartAsync(controller, function, cancellation.Token);
        var operation = await ReachAsync(simulator, start, function, step);

        // Act: a start is stopped with its token.
        await cancellation.CancelAsync();
        operation?.RequestStop();
        simulator.Management.StopEndsMode = true;
        if (step == "cleanup")
        {
            await simulator.PassAsync(RetransmissionDelay);
        }
        else
        {
            if (step is not ("start" or "window" or "stop"))
            {
                simulator.Management.SendProgress(SimulatedNetworkManagement.Failed);
            }

            await simulator.WaitForStopAsync(function);
            simulator.Management.SendCallback(function, simulator.Management.StopCallbackId, SimulatedNetworkManagement.Done);
        }

        var result = await GetResultAsync(start, operation);

        // Assert
        Assert.Equal(step is "start" or "window" or "stop" ? ZWaveNetworkOperationOutcome.NoDevice : ZWaveNetworkOperationOutcome.Unclear, result.Outcome);
        Assert.True(result.IsStopConfirmed);
        Assert.Equal(SimulatedControllerMode.Idle, simulator.Management.Mode);
        Assert.Equal(ZWaveNetworkManagementState.Ready, controller.NetworkManagementState);
    }

    // No answer to a STOP with a callback ID, and no STOP ends the mode until a test allows it, so each step lasts.
    private static SimulatedController CreateSimulator(string step)
    {
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20), SimulatedNodes.BinarySwitch(24));
        simulator.SetNetworkNodes(20);
        simulator.Management.ReportsReady = step != "start";
        simulator.Management.StopAnswer = null;
        simulator.Management.StopEndsMode = false;
        return simulator;
    }

    private static Task<ZWaveController> ConnectAsync(SimulatedController simulator) =>
        simulator.ConnectAsync(SimulatedOperations.Enabled).WaitAsync(TestTimeouts.Default);

    private static Task<ZWaveNetworkOperation> StartAsync(ZWaveController controller, byte function, CancellationToken cancellationToken = default) =>
        function == FunctionId.AddNodeToNetwork
            ? controller.StartAddNodeAsync(Window, onNodeIdAssigned: null, cancellationToken)
            : controller.StartRemoveNodeAsync(Window, cancellationToken);

    private static int CountNodeLists(SimulatedController simulator) =>
        simulator.Stick.ReceivedDataFrames.Count(frame => frame.Function == FunctionId.GetSerialApiInitData);

    // Each status that answers a STOP is the answer to some error.
    private static byte GetAnswer(byte function, string error) => error switch
    {
        "failed" => SimulatedNetworkManagement.Done,
        "unexpected" => SimulatedNetworkManagement.Failed,
        _ => function == FunctionId.AddNodeToNetwork ? SimulatedNetworkManagement.Done : SimulatedNetworkManagement.ProtocolDone
    };

    private static async Task PassLimitAsync(SimulatedController simulator, byte function, string step)
    {
        if (function == FunctionId.AddNodeToNetwork && step == "reported")
        {
            // Nodes 1 (the controller) and 20 are listening. Only this limit starts after the step changed.
            await simulator.PassAsync(TimeSpan.FromMilliseconds(76_000 + 2 * 217));
        }
        else
        {
            simulator.Time.Advance(function == FunctionId.AddNodeToNetwork ? NetworkOperationLimits.AssignedId : NetworkOperationLimits.Removal);
        }
    }

    // The operation of a start that did not return yet is only in its exception.
    private static async Task<ZWaveNetworkOperationResult> GetResultAsync(Task<ZWaveNetworkOperation> start, ZWaveNetworkOperation? operation)
    {
        operation ??= (await Assert.ThrowsAsync<ZWaveNetworkOperationException>(() => start.WaitAsync(TestTimeouts.Default))).Operation;
        return await operation.Completion.WaitAsync(TestTimeouts.Default);
    }

    private static async Task AssertNextConnectionIsReadyAsync(SimulatedController simulator)
    {
        simulator.Stick.AcknowledgementHandler = null;
        simulator.Management.StopEndsMode = true;
        await using var controller = await ConnectAsync(simulator);
        Assert.Equal(ZWaveNetworkManagementState.Ready, controller.NetworkManagementState);
        Assert.Equal(SimulatedControllerMode.Idle, simulator.Management.Mode);
    }

    // Returns the operation, or null while its start did not return.
    private static async Task<ZWaveNetworkOperation?> ReachAsync(SimulatedController simulator, Task<ZWaveNetworkOperation> start, byte function, string step)
    {
        await AsyncTestHelpers.WaitUntilAsync(() => simulator.CountStarts(function) == 1);
        if (step == "start")
        {
            return null;
        }

        var operation = await start.WaitAsync(TestTimeouts.Default);
        if (step is "stop" or "crossed")
        {
            operation.RequestStop();
            await simulator.WaitForStopAsync(function);
        }

        if (step is not ("window" or "stop" or "cleanup"))
        {
            simulator.Management.SendProgress(SimulatedNetworkManagement.NodeFound);
            await operation.WaitForStepAsync(ZWaveNetworkOperationStep.DeviceFound);
        }

        if (step is "reported" or "protocol done")
        {
            simulator.Management.SendNodeId(24);
            await operation.WaitForStepAsync(ZWaveNetworkOperationStep.Finishing);
        }

        switch (step)
        {
            case "error":
                simulator.Management.SendProgress(0x23);
                await simulator.WaitForStopAsync(function);
                break;
            case "protocol done":
                simulator.Management.SendProgress(SimulatedNetworkManagement.ProtocolDone);
                await simulator.WaitForStopAsync(function);
                break;
            case "cleanup":
                // The final STOP is rejected once, and the line stays busy until the delay before its repetition passed.
                var isRejected = false;
                simulator.Management.StopAnswer = SimulatedNetworkManagement.Done;
                simulator.Stick.AcknowledgementHandler = request =>
                {
                    var rejects = !isRejected && request.Function == function && request.Payload[1] == 0;
                    isRejected |= rejects;
                    return rejects ? FakeAcknowledgement.Nak : null;
                };
                simulator.Management.SendProgress(SimulatedNetworkManagement.Failed);
                await simulator.Time.WaitForTimerAsync(RetransmissionDelay);
                break;
        }

        return operation;
    }
}
