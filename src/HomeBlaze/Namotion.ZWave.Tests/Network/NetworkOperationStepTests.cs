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
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(119);
    private static readonly TimeSpan RetransmissionDelay = TimeSpan.FromMilliseconds(100);

    public static TheoryData<byte, string> Steps
    {
        get
        {
            var steps = new TheoryData<byte, string>();
            foreach (var step in new[] { "start", "window", "stop", "found", "reported", "cleanup" })
            {
                steps.Add(FunctionId.AddNodeToNetwork, step);
                steps.Add(FunctionId.RemoveNodeFromNetwork, step);
            }

            steps.Add(FunctionId.AddNodeToNetwork, "protocol done");
            return steps;
        }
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
        if (step is "start" or "window" or "stop")
        {
            await simulator.WaitForStopAsync(function);
            simulator.Management.SendCallback(function, simulator.Management.StopCallbackId, SimulatedNetworkManagement.Done);
        }
        else if (step == "cleanup")
        {
            await simulator.PassAsync(RetransmissionDelay);
        }
        else
        {
            simulator.Management.SendProgress(SimulatedNetworkManagement.Failed);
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
        if (step is "found" or "reported" or "protocol done")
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
            case "stop":
                operation.RequestStop();
                await simulator.WaitForStopAsync(function);
                break;
            case "protocol done":
                simulator.Management.SendProgress(SimulatedNetworkManagement.ProtocolDone);
                await simulator.WaitForStopAsync(function);
                break;
            case "cleanup":
                // The final STOP is rejected once, and the line stays busy until the delay before its repetition passed.
                var isRejected = false;
                simulator.Stick.AcknowledgementHandler = request =>
                {
                    var rejects = !isRejected && request.Function == function;
                    isRejected = true;
                    return rejects ? FakeAcknowledgement.Nak : null;
                };
                simulator.Management.SendProgress(SimulatedNetworkManagement.Failed);
                await simulator.Time.WaitForTimerAsync(RetransmissionDelay);
                break;
        }

        return operation;
    }
}
