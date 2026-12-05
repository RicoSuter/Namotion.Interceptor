using Namotion.Interceptor.Testing;
using Namotion.ZWave.SerialApi;
using Namotion.ZWave.Tests.Testing;
using Namotion.ZWave.Tests.Testing.Simulation;

namespace Namotion.ZWave.Tests.Network;

public class ZWaveNetworkModelTests
{
    [Fact]
    public async Task WhenConnected_ThenEveryNodeHasItsProtocolInfoAndAnInitialStatus()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20), SimulatedNodes.SleepingSensor(21));

        // Act
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(new byte[] { 1, 20, 21 }, controller.Nodes.Keys.Order());
        var own = controller.Nodes[1];
        var plug = controller.Nodes[20];
        var sensor = controller.Nodes[21];
        Assert.Equal(ZWaveNodeStatus.Alive, own.Status);
        Assert.True(own.ProtocolInfo.IsController);
        Assert.Equal(ZWaveNodeStatus.Unknown, plug.Status);
        Assert.True(plug.ProtocolInfo.IsListening);
        Assert.Equal(0x10, plug.ProtocolInfo.GenericDeviceClass);
        Assert.Equal(ZWaveNodeStatus.Asleep, sensor.Status);
        Assert.True(sensor.ProtocolInfo.CanSleep);
        var root = Assert.Single(plug.Endpoints);
        Assert.Equal(0, root.Index);
        Assert.Same(plug, root.Node);
        Assert.Empty(root.SupportedCommandClasses);
        Assert.Empty(root.ControlledCommandClasses);
        Assert.Equal(20, plug.Id);
        Assert.Same(plug, controller.Nodes[20]);
        Assert.Same(root, controller.Nodes[20].Endpoints[0]);
    }

    [Fact]
    public async Task WhenTheControllerHasNoNodeForAnId_ThenThatNodeIsLeftOut()
    {
        // Arrange
        var stick = FakeZWaveStick.CreateWithController();
        stick.RequestHandler = request => request.Function == FunctionId.GetNodeProtocolInfo && request.Payload[0] == 5
            ? [FrameEncoder.Encode(FrameType.Response, FunctionId.GetNodeProtocolInfo, [0x00, 0x00, 0x00, 0x00, 0x00, 0x00])]
            : null;

        // Act
        await using var controller = await ZWaveController.ConnectAsync(stick).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(new byte[] { 1, 2 }, controller.Nodes.Keys.Order());
    }

    [Fact]
    public async Task WhenAProtocolInfoResponseIsTruncated_ThenConnectFailsAndTheStreamIsClosed()
    {
        // Arrange
        var stick = FakeZWaveStick.CreateWithController();
        stick.SetResponse(FunctionId.GetNodeProtocolInfo, 0xD3, 0x9C);

        // Act & Assert
        await Assert.ThrowsAsync<ZWaveException>(() => ZWaveController.ConnectAsync(stick).WaitAsync(TestTimeouts.Default));
        Assert.True(stick.IsDisposed);
    }

    [Fact]
    public async Task WhenAWorkItemIsInvoked_ThenItRunsOnTheDispatchLoopAfterTheFramesBeforeIt()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var ran = false;

        // Act
        await controller.Network.InvokeAsync(() => ran = true).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.True(ran);
    }

    [Fact]
    public async Task WhenWorkItemsAreInvokedFromSeveralThreads_ThenTheyRunOneAtATimeAndInTheOrderOfEachThread()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var executed = new List<(int Thread, int Index)>();
        var running = 0;
        var overlapped = false;

        // Act
        var invocations = await Task.WhenAll(Enumerable.Range(0, 4).Select(thread => Task.Run(() =>
            Enumerable.Range(0, 250).Select(index => controller.Network.InvokeAsync(() =>
            {
                overlapped |= Interlocked.Increment(ref running) != 1;
                executed.Add((thread, index));
                Interlocked.Decrement(ref running);
            })).ToArray())));
        await Task.WhenAll(invocations.SelectMany(tasks => tasks)).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.False(overlapped);
        Assert.Equal(1000, executed.Count);
        foreach (var thread in executed.GroupBy(entry => entry.Thread))
        {
            Assert.Equal(Enumerable.Range(0, 250), thread.Select(entry => entry.Index));
        }
    }

    [Fact]
    public async Task WhenAWorkItemThrows_ThenItsTaskFaultsAndTheNextWorkItemStillRuns()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var ran = false;

        // Act
        var failing = controller.Network.InvokeAsync(() => throw new InvalidOperationException("The work failed."));
        var next = controller.Network.InvokeAsync(() => ran = true);

        // Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => failing.WaitAsync(TestTimeouts.Default));
        Assert.Equal("The work failed.", exception.Message);
        await next.WaitAsync(TestTimeouts.Default);
        Assert.True(ran);
    }

    [Fact]
    public async Task WhenDisposed_ThenInvokingAWorkItemThrowsObjectDisposed()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var network = controller.Network;

        // Act
        await controller.DisposeAsync();

        // Assert
        await Assert.ThrowsAsync<ObjectDisposedException>(() => network.InvokeAsync(() => { }).WaitAsync(TestTimeouts.Default));
        Assert.True(network.Stopping.IsCancellationRequested);
    }

    [Fact]
    public async Task WhenDisposedWhileWorkItemsAreQueued_ThenTheQueuedWorkItemsRunAndDisposalCompletes()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blocking = controller.Network.InvokeAsync(() => gate.Task.Wait(TestTimeouts.Default));
        var queuedRan = false;
        var queued = controller.Network.InvokeAsync(() => queuedRan = true);

        // Act
        var disposal = controller.DisposeAsync().AsTask();
        gate.SetResult();
        await disposal.WaitAsync(TestTimeouts.Default);

        // Assert
        await blocking.WaitAsync(TestTimeouts.Default);
        await queued.WaitAsync(TestTimeouts.Default);
        Assert.True(queuedRan);
        Assert.True(simulator.Stick.IsDisposed);
    }

    [Fact]
    public async Task WhenTheConnectionFails_ThenInvokingAWorkItemThrowsTheConnectionFailure()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var network = controller.Network;
        var node = controller.Nodes[20];

        // Act
        simulator.Stick.Disconnect();
        await AsyncTestHelpers.WaitUntilAsync(() => network.Stopping.IsCancellationRequested);

        // Assert
        await Assert.ThrowsAsync<ZWaveConnectionException>(() => network.InvokeAsync(() => { }).WaitAsync(TestTimeouts.Default));
        Assert.Same(node, controller.Nodes[20]);
    }
}
