using Namotion.Interceptor.Testing;
using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.Network;
using Namotion.ZWave.SerialApi;
using Namotion.ZWave.Tests.Testing.Simulation;

namespace Namotion.ZWave.Tests.Network;

public class SupervisionTests
{
    [Fact]
    public async Task WhenASupervisedReportArrives_ThenASuccessReportIsSentBack()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act
        simulator.SendCommand(20, new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.On }, supervisionSessionId: 5);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => simulator.Nodes[20].Received.Count == 1);
        var (endpoint, command) = simulator.Nodes[20].Received[0];
        var report = Assert.IsType<SupervisionReport>(command);
        Assert.Equal(0, endpoint);
        Assert.Equal(5, report.SessionId);
        Assert.Equal(SupervisionStatus.Success, report.Status);
    }

    [Fact]
    public async Task WhenASupervisedCommandComesFromAnEndpoint_ThenTheReportGoesToThatEndpoint()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.MultiChannelSwitch(30));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act
        simulator.SendCommand(30, new SupervisionGet { SessionId = 7, StatusUpdates = false, EncapsulatedCommandBytes = new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.Off }.Encode(2) }, endpoint: 2);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => simulator.Nodes[30].Received.Count == 1);
        Assert.Equal(2, simulator.Nodes[30].Received[0].Endpoint);
        var sendData = simulator.Stick.ReceivedDataFrames.Single(frame => frame.Function == FunctionId.SendData);
        Assert.Equal((byte)ZWaveCommandClassId.MultiChannel, sendData.Payload[2]);
        Assert.Equal(MultiChannelCmdEncap.CommandId, sendData.Payload[3]);
    }

    [Fact]
    public async Task WhenASupervisedCommandCameThroughMultiInstance_ThenTheReportIsMultiInstanceEncapsulated()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.MultiChannelSwitch(30));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var supervised = new SupervisionGet { SessionId = 9, StatusUpdates = false, EncapsulatedCommandBytes = new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.Off }.Encode(2) }.Encode(2);

        // Act
        simulator.SendCommand(30, new MultiChannelMultiInstanceCmdEncap
        {
            Instance = 2,
            EncapsulatedCommandClass = (ZWaveCommandClassId)supervised[0],
            EncapsulatedCommand = supervised[1],
            Parameter = supervised.AsMemory(2)
        });

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => simulator.Nodes[30].Received.Count == 1);
        Assert.Equal(2, simulator.Nodes[30].Received[0].Endpoint);
        Assert.Equal(9, Assert.IsType<SupervisionReport>(simulator.Nodes[30].Received[0].Command).SessionId);
        var sendData = simulator.Stick.ReceivedDataFrames.Single(frame => frame.Function == FunctionId.SendData);
        Assert.Equal((byte)ZWaveCommandClassId.MultiChannel, sendData.Payload[2]);
        Assert.Equal(MultiChannelMultiInstanceCmdEncap.CommandId, sendData.Payload[3]);
    }

    [Fact]
    public async Task WhenASupervisedCommandCameThroughCrc16_ThenTheReportIsCrc16Encapsulated()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act
        simulator.SendCommand(20, new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.On }, supervisionSessionId: 5, crc16: true);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => simulator.Stick.ReceivedDataFrames.Any(frame => frame.Function == FunctionId.SendData));
        var sendData = simulator.Stick.ReceivedDataFrames.Single(frame => frame.Function == FunctionId.SendData);
        Assert.Equal(Convert.FromHexString("5601" + "6C0205FF00" + "81F0"), sendData.Payload.AsSpan(2, sendData.Payload[1]).ToArray());
    }

    [Fact]
    public async Task WhenTheNodeDoesNotAcknowledgeTheReport_ThenItIsSentAgain()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        simulator.Nodes[20].MissedAcknowledgements = 1;

        // Act
        simulator.SendCommand(20, new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.On }, supervisionSessionId: 5);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => simulator.Nodes[20].Received.Count == 1);
        Assert.IsType<SupervisionReport>(simulator.Nodes[20].Received[0].Command);
        Assert.Equal(2, simulator.Stick.ReceivedDataFrames.Count(frame => frame.Function == FunctionId.SendData));
    }

    [Fact]
    public async Task WhenAGetWaitsForItsReport_ThenTheReportToASupervisedCommandIsNotHeldBack()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        simulator.Nodes[20].DroppedAnswers = 1;
        var get = controller.Nodes[20].Endpoints[0].GetAsync<SwitchBinaryReport>(new SwitchBinaryGet());
        await AsyncTestHelpers.WaitUntilAsync(() => simulator.Nodes[20].Received.Count == 1);

        // Act
        // From endpoint 1, so that the report does not answer the Get of the root device.
        simulator.SendCommand(20, new SupervisionGet { SessionId = 6, StatusUpdates = false, EncapsulatedCommandBytes = new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.On }.Encode(2) }, endpoint: 1);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => simulator.Nodes[20].Received.Count == 2);
        Assert.Equal((byte)1, simulator.Nodes[20].Received[1].Endpoint);
        Assert.IsType<SupervisionReport>(simulator.Nodes[20].Received[1].Command);
        Assert.False(get.IsCompleted);

        simulator.SendCommand(20, new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.Off });
        await get.WaitAsync(TestTimeouts.Default);
    }

    [Fact]
    public async Task WhenTransactionsOfOtherNodesWaitInTheDriver_ThenTheAnswerIsWrittenRightAfterTheTransmissionInFlight()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(2), SimulatedNodes.BinarySwitch(3), SimulatedNodes.BinarySwitch(4), SimulatedNodes.BinarySwitch(20));
        var handler = simulator.Stick.RequestHandler!;
        // The transmission to node 2 gets its response only; the test sends its callback.
        simulator.Stick.RequestHandler = request => request.Function == FunctionId.SendData && request.Payload[0] == 2
            ? [FrameEncoder.Encode(FrameType.Response, FunctionId.SendData, [0x01])]
            : handler(request);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var driver = controller.Network.Driver;
        var command = new BasicSet { Value = 1 }.Encode(1);
        var inFlight = driver.SendDataAsync(2, command, CommandEncoding.DefaultTransmitOptions, CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => simulator.Stick.ReceivedDataFrames.Any(frame => frame.Function == FunctionId.SendData));
        var waiting = new[] { driver.SendDataAsync(3, command, CommandEncoding.DefaultTransmitOptions, CancellationToken.None), driver.SendDataAsync(4, command, CommandEncoding.DefaultTransmitOptions, CancellationToken.None) };
        var raised = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        controller.CommandReceived += (_, _) => raised.TrySetResult();

        // Act
        simulator.SendCommand(20, new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.On }, supervisionSessionId: 5);
        // The answer is queued before the event is raised.
        await raised.Task.WaitAsync(TestTimeouts.Default);
        var callbackId = simulator.Stick.ReceivedDataFrames.Single(frame => frame.Function == FunctionId.SendData).Payload[^1];
        simulator.Stick.SendFrame(FrameType.Request, FunctionId.SendData, callbackId, (byte)ZWaveTransmitStatus.Ok, 0x00, 0x02);
        await inFlight.WaitAsync(TestTimeouts.Default);
        await Task.WhenAll(waiting).WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => simulator.Nodes[20].Received.Count == 1);

        // Assert
        Assert.Equal(new byte[] { 2, 20, 3, 4 }, simulator.Stick.ReceivedDataFrames.Where(frame => frame.Function == FunctionId.SendData).Select(frame => frame.Payload[0]));
        Assert.IsType<SupervisionReport>(simulator.Nodes[20].Received[0].Command);
    }

    [Fact]
    public async Task WhenTheActiveNodesAreChangedAfterTheConnect_ThenTheControllerKeepsTheSetItConnectedWith()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var activeNodeIds = new HashSet<byte>();
        await using var controller = await simulator.ConnectAsync(new ZWaveControllerOptions { ActiveNodeIds = activeNodeIds }).WaitAsync(TestTimeouts.Default);
        activeNodeIds.Add(20);
        var raised = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        controller.CommandReceived += (_, _) => raised.TrySetResult();

        // Act
        simulator.SendCommand(20, new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.On }, supervisionSessionId: 5);
        await raised.Task.WaitAsync(TestTimeouts.Default);
        // An answer is queued before the event is raised, so it would be written before this ping.
        await controller.Nodes[20].PingAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        var sendData = Assert.Single(simulator.Stick.ReceivedDataFrames, frame => frame.Function == FunctionId.SendData);
        Assert.Equal((byte)ZWaveCommandClassId.NoOperation, sendData.Payload[2]);
    }

    [Fact]
    public async Task WhenTheNodeIsNotActive_ThenNoAnswerIsSentButTheReportIsRaised()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var controller = await simulator.ConnectAsync(new ZWaveControllerOptions { ActiveNodeIds = new HashSet<byte>() }).WaitAsync(TestTimeouts.Default);
        var raised = false;
        controller.CommandReceived += (_, _) => Volatile.Write(ref raised, true);

        // Act
        simulator.SendCommand(20, new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.On }, supervisionSessionId: 5);
        await AsyncTestHelpers.WaitUntilAsync(() => Volatile.Read(ref raised));
        await controller.Network.InvokeAsync(() => { }).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.DoesNotContain(simulator.Stick.ReceivedDataFrames, frame => frame.Function == FunctionId.SendData);
    }
}
