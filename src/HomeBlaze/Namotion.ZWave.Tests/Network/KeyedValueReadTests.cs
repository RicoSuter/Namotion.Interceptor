using Namotion.Interceptor.Testing;
using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.Tests.Testing.Simulation;

namespace Namotion.ZWave.Tests.Network;

public class KeyedValueReadTests
{
    private static readonly TimeSpan ReportTimeout = TimeSpan.FromSeconds(1);

    [Fact]
    public async Task WhenAVersion3ThermostatSupportsSetpointTypes_ThenEachTypeOfInterpretationAIsReadOnceAfterTheTypedValues()
    {
        // Arrange
        var node = SimulatedNodes.Thermostat(20, 3, [0x8A], ThermostatSetpointSetpointType.Heating1, ThermostatSetpointSetpointType.Furnace, ThermostatSetpointSetpointType.EnergySaveHeating);
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].State.IsDynamicRefreshDone);

        // Assert
        var commands = node.Received.Select(item => item.Command).ToList();
        Assert.Equal(
            [ThermostatSetpointSetpointType.Heating1, ThermostatSetpointSetpointType.Furnace, ThermostatSetpointSetpointType.EnergySaveHeating],
            commands.OfType<ThermostatSetpointGet>().Select(get => get.SetpointType));
        Assert.True(commands.FindIndex(command => command is BatteryGet) < commands.FindIndex(command => command is ThermostatSetpointGet));
    }

    [Fact]
    public async Task WhenAVersion2ThermostatSetsABitThatTheInterpretationsReadDifferently_ThenTheInterviewKeepsTheTypesTheNodeAnswers()
    {
        // Arrange
        var node = SimulatedNodes.Thermostat(20, 2, [0x82], ThermostatSetpointSetpointType.Heating1, ThermostatSetpointSetpointType.Furnace);
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();

        // The Get of Energy Save Heating waits for its report once the node acknowledged it, so the clock advances only once that wait exists.
        await AsyncTestHelpers.WaitUntilAsync(() => node.Received.Any(item => item.Command is ThermostatSetpointGet { SetpointType: ThermostatSetpointSetpointType.EnergySaveHeating }) && simulator.Time.CountActiveTimers(ReportTimeout) == 1);

        // Act
        simulator.Time.Advance(ReportTimeout);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].State.IsDynamicRefreshDone);

        // Assert
        var supported = controller.Nodes[20].Endpoints[0].CapabilityReports.OfType<ThermostatSetpointSupportedReport>().Single();
        var gets = node.Received.Select(item => item.Command).OfType<ThermostatSetpointGet>().Select(get => get.SetpointType).ToList();
        Assert.Equal<ThermostatSetpointSetpointType>([ThermostatSetpointSetpointType.Heating1, ThermostatSetpointSetpointType.Furnace], supported.GetSupportedSetpointTypes());
        Assert.Equal(
            [ThermostatSetpointSetpointType.Furnace, ThermostatSetpointSetpointType.EnergySaveHeating, ThermostatSetpointSetpointType.Heating1, ThermostatSetpointSetpointType.Furnace],
            gets);
    }

    [Fact]
    public async Task WhenAVersion2ThermostatAnswersTheGetOfAnUnsupportedTypeWithTypeNotSupported_ThenTheConfirmationEndsWithoutWaitingForTheReportTimeout()
    {
        // Arrange
        var node = SimulatedNodes.Thermostat(20, 2, [0x82])
            .On<ThermostatSetpointGet>(get => new ThermostatSetpointReport
            {
                SetpointType = get.SetpointType is ThermostatSetpointSetpointType.Heating1 or ThermostatSetpointSetpointType.Furnace ? get.SetpointType : ThermostatSetpointSetpointType.NotSupported,
                Scale = 0,
                Precision = 1,
                Value = new byte[] { 0x00, 0xD7 }
            });
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].State.IsDynamicRefreshDone);

        // Assert
        var supported = controller.Nodes[20].Endpoints[0].CapabilityReports.OfType<ThermostatSetpointSupportedReport>().Single();
        Assert.Equal<ThermostatSetpointSetpointType>([ThermostatSetpointSetpointType.Heating1, ThermostatSetpointSetpointType.Furnace], supported.GetSupportedSetpointTypes());
        Assert.Equal(
            [ThermostatSetpointSetpointType.Furnace, ThermostatSetpointSetpointType.EnergySaveHeating, ThermostatSetpointSetpointType.Heating1, ThermostatSetpointSetpointType.Furnace],
            node.Received.Select(item => item.Command).OfType<ThermostatSetpointGet>().Select(get => get.SetpointType));
    }

    [Fact]
    public async Task WhenAVersion1ThermostatSetsOnlyBitsBothInterpretationsReadAlike_ThenNoTypeIsConfirmedAndEachIsReadOnce()
    {
        // Arrange
        var node = SimulatedNodes.Thermostat(20, 1, [0x06], ThermostatSetpointSetpointType.Heating1, ThermostatSetpointSetpointType.Cooling1);
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].State.IsDynamicRefreshDone);

        // Assert
        Assert.Equal(
            [ThermostatSetpointSetpointType.Heating1, ThermostatSetpointSetpointType.Cooling1],
            node.Received.Select(item => item.Command).OfType<ThermostatSetpointGet>().Select(get => get.SetpointType));
    }

    [Fact]
    public async Task WhenAVersion1ThermostatSetsABitOfATypeItsVersionLacksInOneInterpretation_ThenOnlyTheTypeOfTheOtherIsConfirmed()
    {
        // Arrange
        var node = SimulatedNodes.Thermostat(20, 1, [0x82], ThermostatSetpointSetpointType.Heating1, ThermostatSetpointSetpointType.Furnace);
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].State.IsDynamicRefreshDone);

        // Assert
        Assert.Equal(
            [ThermostatSetpointSetpointType.Furnace, ThermostatSetpointSetpointType.Heating1, ThermostatSetpointSetpointType.Furnace],
            node.Received.Select(item => item.Command).OfType<ThermostatSetpointGet>().Select(get => get.SetpointType));
    }

    [Fact]
    public async Task WhenANewNodeIsRefreshedBeforeItsThermostatSetpointIsInterviewed_ThenNeitherItsSupportedReportNorItsSetpointsAreRead()
    {
        // Arrange
        var node = SimulatedNodes.Thermostat(20, 3, [0x06], ThermostatSetpointSetpointType.Heating1, ThermostatSetpointSetpointType.Cooling1)
            .On<ManufacturerSpecificGet>(_ => null);
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync(InterviewRetries.DistinctTimeouts).WaitAsync(TestTimeouts.Default);
        controller.StartInterview();

        // The first attempt fails without the Manufacturer Specific Report, so the interview waits for its next attempt
        // with the command classes of the node information listed but none interviewed.
        await AsyncTestHelpers.WaitUntilAsync(() => node.Received.Any(item => item.Command is ManufacturerSpecificGet) && simulator.Time.CountActiveTimers(ReportTimeout) == 1);
        simulator.Time.Advance(ReportTimeout);
        await simulator.Time.WaitForTimerAsync(TimeSpan.FromSeconds(5));

        // Act
        await controller.Nodes[20].RefreshValuesAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        var commands = node.Received.Select(item => item.Command).ToList();
        Assert.Contains(commands, command => command is BatteryGet);
        Assert.DoesNotContain(commands, command => command is ThermostatSetpointSupportedGet or ThermostatSetpointGet);
    }

    [Fact]
    public async Task WhenColorComponentsAndHumiditySetpointsAreSupported_ThenTheRefreshReadsEachOfThem()
    {
        // Arrange
        var node = new SimulatedNode(20, SimulatedNodes.ListeningSwitchProtocolInfo, ZWaveCommandClassId.SwitchColor, ZWaveCommandClassId.HumidityControlSetpoint, ZWaveCommandClassId.ManufacturerSpecific, ZWaveCommandClassId.Version)
            .On<SwitchColorSupportedGet>(_ => new SwitchColorSupportedReport { ColorComponentMask = 0x0C00 })
            .On<SwitchColorGet>(get => new SwitchColorReport { ColorComponentId = get.ColorComponentId, CurrentValue = 128 })
            .On<HumidityControlSetpointSupportedGet>(_ => new HumidityControlSetpointSupportedReport { BitMask = new byte[] { 0x06 } })
            .On<HumidityControlSetpointGet>(get => new HumidityControlSetpointReport { SetpointType = get.SetpointType, Scale = 0, Precision = 0, Value = new byte[] { 0x2D } })
            .On<ManufacturerSpecificGet>(_ => new ManufacturerSpecificReport { ManufacturerId = 0x0086, ProductTypeId = 0x0001, ProductId = 0x005A })
            .AnswersVersions(new() { [ZWaveCommandClassId.SwitchColor] = 3, [ZWaveCommandClassId.HumidityControlSetpoint] = 2, [ZWaveCommandClassId.ManufacturerSpecific] = 2, [ZWaveCommandClassId.Version] = 2 }, firmware: (1, 0));
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].State.IsDynamicRefreshDone);
        var receivedBefore = node.Received.Count;

        // Act
        await controller.Nodes[20].RefreshValuesAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        var commands = node.Received.Skip(receivedBefore).Select(item => item.Command).ToList();
        Assert.Equal([SwitchColorColorComponentId.Red, SwitchColorColorComponentId.Green], commands.OfType<SwitchColorGet>().Select(get => get.ColorComponentId));
        Assert.Equal(
            [HumidityControlSetpointSetpointType.Humidifier, HumidityControlSetpointSetpointType.Dehumidifier],
            commands.OfType<HumidityControlSetpointGet>().Select(get => get.SetpointType));
    }

    [Fact]
    public async Task WhenAColorSwitchDoesNotAnswerItsSupportedGet_ThenTheInterviewAsksOnceAndTheNextRefreshAsksAgain()
    {
        // Arrange
        var node = new SimulatedNode(20, SimulatedNodes.ListeningSwitchProtocolInfo, ZWaveCommandClassId.SwitchColor, ZWaveCommandClassId.ManufacturerSpecific, ZWaveCommandClassId.Version)
            .On<SwitchColorSupportedGet>(_ => null)
            .On<ManufacturerSpecificGet>(_ => new ManufacturerSpecificReport { ManufacturerId = 0x0086, ProductTypeId = 0x0001, ProductId = 0x005A })
            .AnswersVersions(new() { [ZWaveCommandClassId.SwitchColor] = 3, [ZWaveCommandClassId.ManufacturerSpecific] = 2, [ZWaveCommandClassId.Version] = 2 }, firmware: (1, 0));
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => node.Received.Any(item => item.Command is SwitchColorSupportedGet) && simulator.Time.CountActiveTimers(ReportTimeout) == 1);
        simulator.Time.Advance(ReportTimeout);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].State.IsDynamicRefreshDone);
        var supportedGetsOfInterview = node.Received.Count(item => item.Command is SwitchColorSupportedGet);

        // Act
        var refresh = controller.Nodes[20].RefreshValuesAsync();
        await AsyncTestHelpers.WaitUntilAsync(() => node.Received.Count(item => item.Command is SwitchColorSupportedGet) == 2 && simulator.Time.CountActiveTimers(ReportTimeout) == 1);
        simulator.Time.Advance(ReportTimeout);
        await refresh.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(1, supportedGetsOfInterview);
        Assert.Equal(2, node.Received.Count(item => item.Command is SwitchColorSupportedGet));
        Assert.DoesNotContain(node.Received, item => item.Command is SwitchColorGet);
    }
}
