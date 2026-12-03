using System.Collections.Concurrent;
using Namotion.Interceptor.Testing;
using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.Network;
using Namotion.ZWave.Tests.Testing.Simulation;

namespace Namotion.ZWave.Tests.Network;

public class RefreshValuesTests
{
    private static readonly TimeSpan ReportTimeout = TimeSpan.FromSeconds(1);

    [Fact]
    public async Task WhenTheValuesOfAListeningNodeAreRefreshed_ThenEachValueIsReadAgainAndReported()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].State.IsDynamicRefreshDone);
        var reports = new ConcurrentQueue<IZWaveCommand>();
        controller.CommandReceived += (_, args) => reports.Enqueue(args.Received.Command);

        // Act
        await controller.Nodes[20].RefreshValuesAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(2, simulator.Nodes[20].Received.Count(item => item.Command is SwitchBinaryGet));
        Assert.Single(reports.OfType<SwitchBinaryReport>());
        Assert.Single(simulator.Nodes[20].Received, item => item.Command is ManufacturerSpecificGet);
    }

    [Fact]
    public async Task WhenTheValuesOfASleepingNodeAreRefreshed_ThenTheRequestsWaitForItsWakeUpAndItIsSentBackToSleepAfterwards()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        simulator.WakeUp(21);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[21].State.IsDynamicRefreshDone);
        await simulator.AdvanceUntilAsleepAsync(controller.Nodes[21]);
        var batteryGetsBefore = simulator.Nodes[21].Received.Count(item => item.Command is BatteryGet);

        // Act
        var refresh = controller.Nodes[21].RefreshValuesAsync();
        await controller.Network.InvokeAsync(() => { }).WaitAsync(TestTimeouts.Default);
        var isCompleteWhileAsleep = refresh.IsCompleted;
        simulator.WakeUp(21);
        await refresh.WaitAsync(TestTimeouts.Default);
        await simulator.AdvanceUntilAsleepAsync(controller.Nodes[21]);

        // Assert
        Assert.False(isCompleteWhileAsleep);
        Assert.Equal(batteryGetsBefore + 1, simulator.Nodes[21].Received.Count(item => item.Command is BatteryGet));
        Assert.Equal(2, simulator.Nodes[21].Received.Count(item => item.Command is SensorMultilevelGet));
        Assert.IsType<WakeUpNoMoreInformation>(simulator.Nodes[21].Received[^1].Command);
    }

    [Fact]
    public async Task WhenTheNodeDoesNotAcknowledge_ThenTheRefreshFailsWithTheTransmitFailure()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].State.IsDynamicRefreshDone);
        simulator.Nodes[20].IsDead = true;

        // Act & Assert
        await Assert.ThrowsAsync<ZWaveTransmitException>(() => controller.Nodes[20].RefreshValuesAsync().WaitAsync(TestTimeouts.Default));
    }

    [Fact]
    public async Task WhenRefreshValuesReachesAnEndpointThatAReinterviewSetAside_ThenItFaultsWithInvalidOperationException()
    {
        // Arrange
        var node = SimulatedNodes.MultiChannelSwitch(30);
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[30].State.IsDynamicRefreshDone);
        node.On<SwitchBinaryGet>(_ => null, endpoint: 1);
        var reportTimersBefore = simulator.Time.Timers.Count(timer => timer.DueTime == ReportTimeout);

        // The refresh waits for the report of endpoint 1 while the reinterview sets the endpoints aside; the reinterview's
        // first attempt fails, so that it does not find them again meanwhile.
        var refresh = controller.Nodes[30].RefreshValuesAsync();
        await simulator.Time.WaitForTimerAsync(ReportTimeout, reportTimersBefore + 1);
        simulator.RejectedRequestNodeInfo = 1;
        var reinterview = controller.Nodes[30].ReinterviewAsync();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[30].Endpoints.Length == 1);

        // Act
        simulator.Time.Advance(ReportTimeout);
        var exception = await Record.ExceptionAsync(() => refresh.WaitAsync(TestTimeouts.Default));
        var endpoint2GetsAfterRefresh = node.Received.Count(item => item is { Endpoint: 2, Command: SwitchBinaryGet });
        node.On<SwitchBinaryGet>(_ => new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.Off }, endpoint: 1);
        await simulator.Time.WaitForTimerAsync(TimeSpan.FromSeconds(5));
        simulator.Time.Advance(TimeSpan.FromSeconds(5));
        var outcome = await reinterview.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.IsType<InvalidOperationException>(exception);
        Assert.Equal(1, endpoint2GetsAfterRefresh);
        Assert.Equal(ZWaveInterviewOutcome.Complete, outcome);
    }

    [Fact]
    public async Task WhenAReinterviewSetsAnEndpointAsideWhileItIsRead_ThenItsOtherValuesAreNotSkippedAndTheRefreshFaults()
    {
        // Arrange
        var node = SimulatedNodes.MultiChannelSwitch(30)
            .On<MultiChannelEndPointGet>(_ => new MultiChannelEndPointReport { Identical = false, Dynamic = false, IndividualEndPoints = 1, AggregatedEndPoints = 0 })
            .On<MultiChannelCapabilityGet>(get => new MultiChannelCapabilityReport { EndPoint = get.EndPoint, Dynamic = false, GenericDeviceClass = 0x10, SpecificDeviceClass = 0x01, CommandClassList = new byte[] { (byte)ZWaveCommandClassId.SwitchBinary, (byte)ZWaveCommandClassId.SensorAlarm } })
            .On<SensorAlarmSupportedGet>(_ => new SensorAlarmSupportedReport { BitMask = new byte[] { 0x02 } }, endpoint: 1)
            .On<SensorAlarmGet>(get => new SensorAlarmReport { SourceNodeId = 30, SensorType = get.SensorType, SensorState = 0, Seconds = 0 }, endpoint: 1)
            .AnswersVersions(new() { [ZWaveCommandClassId.MultiChannel] = 4, [ZWaveCommandClassId.ManufacturerSpecific] = 2, [ZWaveCommandClassId.Version] = 2, [ZWaveCommandClassId.SwitchBinary] = 1, [ZWaveCommandClassId.SensorAlarm] = 1 }, firmware: (2, 1));
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[30].State.IsDynamicRefreshDone);
        var sensorAlarmGetsBefore = node.Received.Count(item => item.Command is SensorAlarmGet);
        node.On<SwitchBinaryGet>(_ => null, endpoint: 1);
        var switchGetsBefore = node.Received.Count(item => item.Command is SwitchBinaryGet);

        // The refresh waits for the switch report while the reinterview sets the endpoint aside; the sensor alarms follow.
        var refresh = controller.Nodes[30].RefreshValuesAsync();
        await AsyncTestHelpers.WaitUntilAsync(() => node.Received.Count(item => item.Command is SwitchBinaryGet) == switchGetsBefore + 1);
        simulator.RejectedRequestNodeInfo = 1;
        var reinterview = controller.Nodes[30].ReinterviewAsync();
        await simulator.Time.WaitForTimerAsync(TimeSpan.FromSeconds(5));

        // Act
        simulator.SendCommand(30, new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.Off }, endpoint: 1);
        var exception = await Record.ExceptionAsync(() => refresh.WaitAsync(TestTimeouts.Default));

        // Assert
        Assert.Equal(1, sensorAlarmGetsBefore);
        Assert.False(reinterview.IsCompleted);
        Assert.IsType<InvalidOperationException>(exception);
    }

    [Fact]
    public async Task WhenRefreshValuesReadsTheEmptiedStateOfAnEndpointThatIsListedAgainRightAfter_ThenItFaultsWithInvalidOperationException()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.MultiChannelSwitch(30));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[30].State.IsDynamicRefreshDone);
        var node = controller.Nodes[30];

        // What the refresh sees when the interview finds the endpoint again between its reads of the state and of the list.
        await controller.Network.InvokeAsync(() => node.Endpoints[2].State = EndpointState.SetAside).WaitAsync(TestTimeouts.Default);

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() => node.RefreshValuesAsync().WaitAsync(TestTimeouts.Default));
    }

    [Fact]
    public async Task WhenACommandClassHasNoTypedRefresh_ThenItsParameterlessValueGetsAreSentOncePerRefreshAfterTheTypedOnes()
    {
        // Arrange
        var simulator = new SimulatedController(ThermostatWithBattery(20));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].State.IsDynamicRefreshDone);
        var reports = new ConcurrentQueue<IZWaveCommand>();
        controller.CommandReceived += (_, args) => reports.Enqueue(args.Received.Command);
        var receivedBefore = simulator.Nodes[20].Received.Count;

        // Act
        await controller.Nodes[20].RefreshValuesAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        var commands = simulator.Nodes[20].Received.Skip(receivedBefore).Select(item => item.Command).ToList();
        Assert.Single(commands, command => command is ThermostatModeGet);
        Assert.Single(commands, command => command is ThermostatOperatingStateGet);
        Assert.True(commands.FindIndex(command => command is BatteryGet) < commands.FindIndex(command => command is ThermostatModeGet));
        Assert.Equal(ThermostatModeMode.Heat, Assert.Single(reports.OfType<ThermostatModeReport>()).Mode);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public async Task WhenAValueGetNeedsVersionTwo_ThenItIsSentOnlyWhereTheEndpointVersionHasIt(byte protectionVersion, bool isSent)
    {
        // Arrange
        var simulator = new SimulatedController(ProtectedSwitch(20, protectionVersion));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].State.IsDynamicRefreshDone);

        // Assert
        var commands = simulator.Nodes[20].Received.Select(item => item.Command).ToList();
        Assert.Single(commands, command => command is ProtectionGet);
        Assert.Equal(isSent ? 1 : 0, commands.Count(command => command is ProtectionEcGet));
        Assert.Equal(isSent ? 1 : 0, commands.Count(command => command is ProtectionTimeoutGet));
    }

    [Fact]
    public async Task WhenAValueGetGetsNoReport_ThenTheRefreshGoesOnWithTheNextGet()
    {
        // Arrange
        var node = ThermostatWithBattery(20).On<ThermostatModeGet>(_ => null);
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();

        // The Get waits for its report once the node acknowledged it, so the clock advances only once that wait exists.
        await AsyncTestHelpers.WaitUntilAsync(() => node.Received.Any(item => item.Command is ThermostatModeGet) && simulator.Time.CountActiveTimers(ReportTimeout) == 1);

        // Act
        simulator.Time.Advance(ReportTimeout);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].State.IsDynamicRefreshDone);

        // Assert
        Assert.Single(node.Received, item => item.Command is ThermostatOperatingStateGet);
    }

    [Fact]
    public async Task WhenEndpointsHaveCommandClassesWithoutTypedRefresh_ThenTheirValueGetsAreSentAfterTheTypedValuesOfAllEndpoints()
    {
        // Arrange
        var node = MultiChannelThermostatSwitch(30);
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[30].State.IsDynamicRefreshDone);
        var receivedBefore = node.Received.Count;

        // Act
        await controller.Nodes[30].RefreshValuesAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        var received = node.Received.Skip(receivedBefore).ToList();
        var lastSwitchGet = received.FindLastIndex(item => item.Command is SwitchBinaryGet);
        Assert.Equal(2, received[lastSwitchGet].Endpoint);
        Assert.True(lastSwitchGet < received.FindIndex(item => item.Command is ThermostatModeGet));
        Assert.Equal([1, 2], received.Where(item => item.Command is ThermostatModeGet).Select(item => (int)item.Endpoint));
    }

    [Fact]
    public async Task WhenTheNodeIsNotActive_ThenRefreshThrows()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var controller = await simulator.ConnectAsync(new ZWaveControllerOptions { ActiveNodeIds = new HashSet<byte>() }).WaitAsync(TestTimeouts.Default);

        // Act & Assert
        Assert.Throws<InvalidOperationException>(() => { _ = controller.Nodes[20].RefreshValuesAsync(); });
        Assert.Throws<InvalidOperationException>(() => { _ = controller.Nodes[SimulatedController.OwnNodeId].RefreshValuesAsync(); });
        Assert.Empty(simulator.Nodes[20].Received);
    }

    // A thermostat with Battery v1 (87 %), Thermostat Mode v3 (heat), Thermostat Operating State v1 (idle), Manufacturer
    // Specific v2 and Version v2; neither thermostat command class has a typed refresh.
    private static SimulatedNode ThermostatWithBattery(byte nodeId) =>
        new SimulatedNode(nodeId, SimulatedNodes.ListeningSwitchProtocolInfo, ZWaveCommandClassId.Battery, ZWaveCommandClassId.ThermostatMode, ZWaveCommandClassId.ThermostatOperatingState, ZWaveCommandClassId.ManufacturerSpecific, ZWaveCommandClassId.Version)
            .On<BatteryGet>(_ => new BatteryReport { BatteryLevel = 87 })
            .On<ThermostatModeGet>(_ => new ThermostatModeReport { Mode = ThermostatModeMode.Heat })
            .On<ThermostatOperatingStateGet>(_ => new ThermostatOperatingStateReport { OperatingState = ThermostatOperatingStateOperatingState.Idle })
            .On<ManufacturerSpecificGet>(_ => new ManufacturerSpecificReport { ManufacturerId = 0x0086, ProductTypeId = 0x0001, ProductId = 0x005A })
            .AnswersVersions(new() { [ZWaveCommandClassId.Battery] = 1, [ZWaveCommandClassId.ThermostatMode] = 3, [ZWaveCommandClassId.ThermostatOperatingState] = 1, [ZWaveCommandClassId.ManufacturerSpecific] = 2, [ZWaveCommandClassId.Version] = 2 }, firmware: (1, 0));

    // A Multi Channel v4 node with two endpoints that have Binary Switch v1 (off) and Thermostat Mode v3 (heat), Manufacturer
    // Specific v2 and Version v2.
    private static SimulatedNode MultiChannelThermostatSwitch(byte nodeId)
    {
        var node = new SimulatedNode(nodeId, SimulatedNodes.ListeningSwitchProtocolInfo, ZWaveCommandClassId.MultiChannel, ZWaveCommandClassId.ManufacturerSpecific, ZWaveCommandClassId.Version)
            .On<MultiChannelEndPointGet>(_ => new MultiChannelEndPointReport { Identical = false, Dynamic = false, IndividualEndPoints = 2, AggregatedEndPoints = 0 })
            .On<MultiChannelCapabilityGet>(get => new MultiChannelCapabilityReport { EndPoint = get.EndPoint, Dynamic = false, GenericDeviceClass = 0x08, SpecificDeviceClass = 0x06, CommandClassList = new byte[] { (byte)ZWaveCommandClassId.SwitchBinary, (byte)ZWaveCommandClassId.ThermostatMode } })
            .On<ManufacturerSpecificGet>(_ => new ManufacturerSpecificReport { ManufacturerId = 0x0086, ProductTypeId = 0x0003, ProductId = 0x0084 })
            .AnswersVersions(new() { [ZWaveCommandClassId.MultiChannel] = 4, [ZWaveCommandClassId.ManufacturerSpecific] = 2, [ZWaveCommandClassId.Version] = 2, [ZWaveCommandClassId.SwitchBinary] = 1, [ZWaveCommandClassId.ThermostatMode] = 3 }, firmware: (1, 0));
        foreach (var endpoint in new byte[] { 1, 2 })
        {
            node.On<SwitchBinaryGet>(_ => new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.Off }, endpoint);
            node.On<ThermostatModeGet>(_ => new ThermostatModeReport { Mode = ThermostatModeMode.Heat }, endpoint);
        }

        return node;
    }

    // A switch with Protection in the given version (local protection off; from version 2 also no exclusive control node
    // and no timeout), Manufacturer Specific v2 and Version v2.
    private static SimulatedNode ProtectedSwitch(byte nodeId, byte protectionVersion) =>
        new SimulatedNode(nodeId, SimulatedNodes.ListeningSwitchProtocolInfo, ZWaveCommandClassId.Protection, ZWaveCommandClassId.ManufacturerSpecific, ZWaveCommandClassId.Version)
            .On<ProtectionGet>(_ => new ProtectionReport { LocalProtectionState = 0 })
            .On<ProtectionEcGet>(_ => new ProtectionEcReport { NodeId = 0 })
            .On<ProtectionTimeoutGet>(_ => new ProtectionTimeoutReport { Timeout = 0 })
            .On<ManufacturerSpecificGet>(_ => new ManufacturerSpecificReport { ManufacturerId = 0x0086, ProductTypeId = 0x0001, ProductId = 0x005A })
            .AnswersVersions(new() { [ZWaveCommandClassId.Protection] = protectionVersion, [ZWaveCommandClassId.ManufacturerSpecific] = 2, [ZWaveCommandClassId.Version] = 2 }, firmware: (1, 0));
}
