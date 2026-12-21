using Namotion.Interceptor.Testing;
using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.SerialApi;

namespace Namotion.ZWave.Tests.Testing.Simulation;

public class SimulatedControllerTests
{
    [Fact]
    public async Task WhenAListeningNodeIsSentAGet_ThenItAcknowledgesAndReports()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var driver = await simulator.StartDriverAsync();

        // Act
        var result = await driver.SendDataAsync(20, new SwitchBinaryGet().Encode(1), 0x25, CancellationToken.None).WaitAsync(TestTimeouts.Default);
        var report = await driver.UnsolicitedFrames.ReadAsync().AsTask().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(ZWaveTransmitStatus.Ok, result.TransmitStatus);
        Assert.True(ApplicationFrames.TryParseApplicationCommand(report, out var source, out var command));
        Assert.Equal(20, source);
        Assert.IsType<SwitchBinaryReport>(ZWaveCommandDecoder.Decode(command.Span));
        Assert.IsType<SwitchBinaryGet>(Assert.Single(simulator.Nodes[20].Received).Command);
    }

    [Fact]
    public async Task WhenADeadNodeIsSentACommand_ThenTheCallbackSaysNoAck()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.Dead(9));
        await using var driver = await simulator.StartDriverAsync();

        // Act
        var result = await driver.SendDataAsync(9, new byte[] { 0x00 }, 0x01, CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(ZWaveTransmitStatus.NoAck, result.TransmitStatus);
        Assert.Empty(simulator.Nodes[9].Received);
    }

    [Fact]
    public async Task WhenAnEndpointIsAddressedThroughMultiChannel_ThenTheReplyComesFromThatEndpoint()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.MultiChannelSwitch(30));
        await using var driver = await simulator.StartDriverAsync();
        var get = ZWaveEncapsulation.Encode(new SwitchBinaryGet(), 1, endpoint: 2, multiChannelVersion: 4);

        // Act
        await driver.SendDataAsync(30, get, 0x25, CancellationToken.None).WaitAsync(TestTimeouts.Default);
        var frame = await driver.UnsolicitedFrames.ReadAsync().AsTask().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.True(ApplicationFrames.TryParseApplicationCommand(frame, out _, out var command));
        var received = Assert.Single(ZWaveEncapsulation.Decode(command.Span));
        Assert.Equal(2, received.Endpoint);
        Assert.IsType<SwitchBinaryReport>(received.Command);
        Assert.Equal(2, simulator.Nodes[30].Received[0].Endpoint);
    }

    [Fact]
    public async Task WhenASleepingNodeIsAsleep_ThenItDoesNotAcknowledgeUntilItWakesUp()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        await using var driver = await simulator.StartDriverAsync();

        // Act
        var asleep = await driver.SendDataAsync(21, new BatteryGet().Encode(1), 0x25, CancellationToken.None).WaitAsync(TestTimeouts.Default);
        simulator.WakeUp(21);
        var notification = await driver.UnsolicitedFrames.ReadAsync().AsTask().WaitAsync(TestTimeouts.Default);
        var awake = await driver.SendDataAsync(21, new BatteryGet().Encode(1), 0x25, CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(ZWaveTransmitStatus.NoAck, asleep.TransmitStatus);
        Assert.True(ApplicationFrames.TryParseApplicationCommand(notification, out _, out var command));
        Assert.IsType<WakeUpNotification>(ZWaveCommandDecoder.Decode(command.Span));
        Assert.Equal(ZWaveTransmitStatus.Ok, awake.TransmitStatus);
    }

    [Fact]
    public async Task WhenASleepingNodeIsSentWakeUpNoMoreInformation_ThenItFallsAsleepAgain()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        await using var driver = await simulator.StartDriverAsync();
        simulator.WakeUp(21);
        await driver.UnsolicitedFrames.ReadAsync().AsTask().WaitAsync(TestTimeouts.Default);

        // Act
        var noMoreInformation = await driver.SendDataAsync(21, new WakeUpNoMoreInformation().Encode(1), 0x25, CancellationToken.None).WaitAsync(TestTimeouts.Default);
        var afterwards = await driver.SendDataAsync(21, new BatteryGet().Encode(1), 0x25, CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(ZWaveTransmitStatus.Ok, noMoreInformation.TransmitStatus);
        Assert.Equal(ZWaveTransmitStatus.NoAck, afterwards.TransmitStatus);
        Assert.False(simulator.Nodes[21].IsAwake);
    }

    [Fact]
    public async Task WhenNodeInformationIsRequested_ThenTheNodeInformationFrameAnswers()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var driver = await simulator.StartDriverAsync();

        // Act
        var callback = await driver.SendCallbackRequestAsync(FunctionId.RequestNodeInfo, new byte[] { 20 }, SerialApiCallback.NodeInfo(20), immediate: false, CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.NotNull(callback);
        Assert.True(ApplicationFrames.TryParseNodeInformation(callback.Value.Payload, out var information));
        Assert.Equal(20, information.NodeId);
        Assert.Equal(0x10, information.GenericDeviceClass);
        Assert.Contains(ZWaveCommandClassId.SwitchBinary, information.CommandClasses.Supported);
    }

    [Fact]
    public async Task WhenNodeInformationIsRequestedFromADeadNode_ThenTheRequestFails()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.Dead(9));
        await using var driver = await simulator.StartDriverAsync();

        // Act
        var callback = await driver.SendCallbackRequestAsync(FunctionId.RequestNodeInfo, new byte[] { 9 }, SerialApiCallback.NodeInfo(9), immediate: false, CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.NotNull(callback);
        Assert.Equal(ApplicationUpdateType.NodeInfoRequestFailed, callback.Value.Payload[0]);
    }

    [Fact]
    public async Task WhenTheProtocolInfoOfANodeIsRequested_ThenTheNodeAnswersFromTheControllerMemory()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        await using var driver = await simulator.StartDriverAsync();

        // Act
        var node = await driver.SendRequestAsync(FunctionId.GetNodeProtocolInfo, new byte[] { 21 }, CancellationToken.None).WaitAsync(TestTimeouts.Default);
        var unknown = await driver.SendRequestAsync(FunctionId.GetNodeProtocolInfo, new byte[] { 50 }, CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.True(ApplicationFrames.TryParseProtocolInfo(node.Payload, out var protocolInfo));
        Assert.False(protocolInfo.IsListening);
        Assert.Equal(0x21, protocolInfo.GenericDeviceClass);
        Assert.False(ApplicationFrames.TryParseProtocolInfo(unknown.Payload, out _));
    }

    [Fact]
    public async Task WhenSendDataIsRejected_ThenTheResultIsNotAccepted()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20)) { RejectedSendData = 1 };
        await using var driver = await simulator.StartDriverAsync();

        // Act
        var rejected = await driver.SendDataAsync(20, new SwitchBinaryGet().Encode(1), 0x25, CancellationToken.None).WaitAsync(TestTimeouts.Default);
        var accepted = await driver.SendDataAsync(20, new SwitchBinaryGet().Encode(1), 0x25, CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.False(rejected.IsAccepted);
        Assert.True(accepted.IsAccepted);
        Assert.Single(simulator.Nodes[20].Received);
    }

    [Fact]
    public async Task WhenANodeMissesAnAcknowledgementOrDropsAnAnswer_ThenOnlyThatTransmissionIsAffected()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        simulator.Nodes[20].MissedAcknowledgements = 1;
        simulator.Nodes[20].DroppedAnswers = 1;
        await using var driver = await simulator.StartDriverAsync();

        // Act
        var missed = await driver.SendDataAsync(20, new SwitchBinaryGet().Encode(1), 0x25, CancellationToken.None).WaitAsync(TestTimeouts.Default);
        var dropped = await driver.SendDataAsync(20, new SwitchBinaryGet().Encode(1), 0x25, CancellationToken.None).WaitAsync(TestTimeouts.Default);
        var answered = await driver.SendDataAsync(20, new SwitchBinaryGet().Encode(1), 0x25, CancellationToken.None).WaitAsync(TestTimeouts.Default);
        var report = await driver.UnsolicitedFrames.ReadAsync().AsTask().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(ZWaveTransmitStatus.NoAck, missed.TransmitStatus);
        Assert.Equal(ZWaveTransmitStatus.Ok, dropped.TransmitStatus);
        Assert.Equal(ZWaveTransmitStatus.Ok, answered.TransmitStatus);
        Assert.Equal(2, simulator.Nodes[20].Received.Count);
        Assert.True(ApplicationFrames.TryParseApplicationCommand(report, out _, out _));
        Assert.False(driver.UnsolicitedFrames.TryRead(out _));
    }

    [Fact]
    public async Task WhenANodeSendsASupervisedCommandWithCrc16_ThenTheHostDecodesAllLayers()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.MultiChannelSwitch(30));
        await using var driver = await simulator.StartDriverAsync();

        // Act
        simulator.SendCommand(30, new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.On }, endpoint: 1, supervisionSessionId: 5, crc16: true);
        var frame = await driver.UnsolicitedFrames.ReadAsync().AsTask().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.True(ApplicationFrames.TryParseApplicationCommand(frame, out var source, out var command));
        Assert.Equal(30, source);
        var received = Assert.Single(ZWaveEncapsulation.Decode(command.Span));
        Assert.Equal(1, received.Endpoint);
        Assert.IsType<SwitchBinaryReport>(received.Command);
        Assert.Equal(5, received.Supervision?.SessionId ?? 0);
        Assert.True(received.Encapsulation.HasFlag(ZWaveEncapsulationLayers.Crc16));
    }

    [Fact]
    public async Task WhenAControllerConnectsToTheSimulator_ThenItReadsTheHomeIdAndOwnNodeId()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20), SimulatedNodes.SleepingSensor(21));

        // Act
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(SimulatedController.HomeId, controller.HomeId);
        Assert.Equal(SimulatedController.OwnNodeId, controller.OwnNodeId);
    }

    [Fact]
    public async Task WhenEveryScriptedRequestOfThePresetsIsSent_ThenEachAnswerDecodesAsItsReport()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20), SimulatedNodes.SleepingSensor(21), SimulatedNodes.MultiChannelSwitch(30));
        simulator.Nodes[21].IsAwake = true;
        await using var driver = await simulator.StartDriverAsync();
        var requests = new (byte NodeId, byte Endpoint, IZWaveCommand Get, Type Report)[]
        {
            (20, 0, new SwitchBinaryGet(), typeof(SwitchBinaryReport)),
            (20, 0, new ManufacturerSpecificGet(), typeof(ManufacturerSpecificReport)),
            (20, 0, new VersionGet(), typeof(VersionReport)),
            (20, 0, new VersionCommandClassGet { RequestedCommandClass = ZWaveCommandClassId.SwitchBinary }, typeof(VersionCommandClassReport)),
            (21, 0, new BatteryGet(), typeof(BatteryReport)),
            (21, 0, new WakeUpIntervalGet(), typeof(WakeUpIntervalReport)),
            (21, 0, new WakeUpIntervalCapabilitiesGet(), typeof(WakeUpIntervalCapabilitiesReport)),
            (21, 0, new SensorMultilevelSupportedGetSensor(), typeof(SensorMultilevelSupportedSensorReport)),
            (21, 0, new SensorMultilevelSupportedGetScale { SensorType = SensorMultilevelSensorType.Temperature }, typeof(SensorMultilevelSupportedScaleReport)),
            (21, 0, new SensorMultilevelGet(), typeof(SensorMultilevelReport)),
            (21, 0, new ManufacturerSpecificGet(), typeof(ManufacturerSpecificReport)),
            (21, 0, new VersionGet(), typeof(VersionReport)),
            (30, 0, new MultiChannelEndPointGet(), typeof(MultiChannelEndPointReport)),
            (30, 0, new MultiChannelCapabilityGet { EndPoint = 1 }, typeof(MultiChannelCapabilityReport)),
            (30, 0, new ManufacturerSpecificGet(), typeof(ManufacturerSpecificReport)),
            (30, 0, new VersionCommandClassGet { RequestedCommandClass = ZWaveCommandClassId.MultiChannel }, typeof(VersionCommandClassReport)),
            (30, 1, new SwitchBinaryGet(), typeof(SwitchBinaryReport))
        };

        foreach (var (nodeId, endpoint, get, reportType) in requests)
        {
            // Act
            var bytes = ZWaveEncapsulation.Encode(get, ZWaveCommandClasses.GetLatestVersion(get.CommandClass), endpoint, multiChannelVersion: 4);
            var result = await driver.SendDataAsync(nodeId, bytes, 0x25, CancellationToken.None).WaitAsync(TestTimeouts.Default);
            var frame = await driver.UnsolicitedFrames.ReadAsync().AsTask().WaitAsync(TestTimeouts.Default);

            // Assert
            Assert.Equal(ZWaveTransmitStatus.Ok, result.TransmitStatus);
            Assert.True(ApplicationFrames.TryParseApplicationCommand(frame, out var source, out var command));
            Assert.Equal(nodeId, source);
            var received = Assert.Single(ZWaveEncapsulation.Decode(command.Span));
            Assert.Equal(endpoint, received.Endpoint);
            Assert.IsType(reportType, received.Command);
        }
    }
}
