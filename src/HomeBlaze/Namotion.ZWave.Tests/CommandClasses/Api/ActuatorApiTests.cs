using Namotion.Interceptor.Testing;
using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.Tests.Testing.Simulation;

namespace Namotion.ZWave.Tests.CommandClasses.Api;

public class ActuatorApiTests
{
    [Fact]
    public async Task WhenABinarySwitchIsTurnedOn_ThenItReportsOn()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var api = controller.Nodes[20].Endpoints[0].SwitchBinary;

        // Act
        await api.SetAsync(true).WaitAsync(TestTimeouts.Default);
        var report = await api.GetAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.True(report.IsOn);
        Assert.Equal(SwitchBinaryTargetValue.On, Assert.IsType<SwitchBinarySet>(simulator.Nodes[20].Received[0].Command).TargetValue);
    }

    [Fact]
    public async Task WhenTheVersionOfACommandClassIsQueried_ThenTheReportForThatCommandClassIsReturned()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act
        var version = await controller.Nodes[20].Endpoints[0].Version.GetCommandClassVersionAsync(ZWaveCommandClassId.ManufacturerSpecific).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(2, version);
    }

    [Fact]
    public async Task WhenTheManufacturerSpecificReportIsRead_ThenTheIdentityIsReturned()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act
        var report = await controller.Nodes[20].Endpoints[0].ManufacturerSpecific.GetAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal((ushort)0x0086, report.ManufacturerId);
        Assert.Equal((ushort)0x005A, report.ProductId);
    }

    [Fact]
    public async Task WhenAConfigurationParameterIsSet_ThenTheSetCarriesTheSignedValueInItsSize()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20).On<ConfigurationSet>(_ => null));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act
        await controller.Nodes[20].Endpoints[0].Configuration.SetAsync(3, -2, 2).WaitAsync(TestTimeouts.Default);

        // Assert
        var set = Assert.IsType<ConfigurationSet>(simulator.Nodes[20].Received[0].Command);
        Assert.Equal(3, set.ParameterNumber);
        Assert.False(set.Default);
        Assert.Equal(new byte[] { 0xFF, 0xFE }, set.ConfigurationValue.ToArray());
    }

    [Fact]
    public async Task WhenAConfigurationParameterIsRead_ThenTheReportOfThatParameterIsReturned()
    {
        // Arrange
        // The node answers with another parameter first; the report of the requested parameter follows.
        var node = SimulatedNodes.BinarySwitch(20)
            .On<ConfigurationGet>(_ => new ConfigurationReport { ParameterNumber = 3, ConfigurationValue = new byte[] { 0x01 } });
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var configuration = controller.Nodes[20].Endpoints[0].Configuration;

        // Act
        var get = configuration.GetAsync(7);
        await AsyncTestHelpers.WaitUntilAsync(() => node.Received.Count == 1);
        simulator.SendCommand(20, new ConfigurationReport { ParameterNumber = 7, ConfigurationValue = new byte[] { 0x00, 0x07 } });
        var report = await get.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(7, report.ParameterNumber);
        Assert.Equal(7, report.Value);
    }

    [Fact]
    public async Task WhenAConfigurationParameterIsReset_ThenTheSetCarriesTheDefaultFlag()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20).On<ConfigurationSet>(_ => null));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act
        await controller.Nodes[20].Endpoints[0].Configuration.ResetToDefaultAsync(5).WaitAsync(TestTimeouts.Default);

        // Assert
        var set = Assert.IsType<ConfigurationSet>(simulator.Nodes[20].Received[0].Command);
        Assert.Equal(5, set.ParameterNumber);
        Assert.True(set.Default);
    }

    [Theory]
    [InlineData(100)]
    [InlineData(0xFE)]
    public async Task WhenABasicValueIsOutOfRange_ThenSetThrowsBeforeSending(byte value)
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => controller.Nodes[20].Endpoints[0].Basic.SetAsync(value));
        Assert.Empty(simulator.Nodes[20].Received);
    }

    [Fact]
    public async Task WhenAMultilevelLevelIsOutOfRange_ThenSetThrowsBeforeSending()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => controller.Nodes[20].Endpoints[0].SwitchMultilevel.SetAsync(100));
        Assert.Empty(simulator.Nodes[20].Received);
    }

    [Fact]
    public async Task WhenALevelChangeStartLevelIsOutOfRange_ThenStartLevelChangeThrowsBeforeSending()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => controller.Nodes[20].Endpoints[0].SwitchMultilevel.StartLevelChangeAsync(up: true, startLevel: 100));
        Assert.Empty(simulator.Nodes[20].Received);
    }

    [Fact]
    public async Task WhenAMultilevelLevelIsSetWithADurationInVersion2_ThenTheSetCarriesTheDuration()
    {
        // Arrange
        var node = SimulatedNodes.BinarySwitch(20).On<SwitchMultilevelSet>(_ => null);
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var endpoint = controller.Nodes[20].Endpoints[0];
        await ApiTestState.SetVersionAsync(controller, endpoint, ZWaveCommandClassId.SwitchMultilevel, 2);

        // Act
        await endpoint.SwitchMultilevel.SetAsync(0xFF, duration: 5).WaitAsync(TestTimeouts.Default);

        // Assert
        var set = Assert.IsType<SwitchMultilevelSet>(simulator.Nodes[20].Received[0].Command);
        Assert.Equal(0xFF, set.Value);
        Assert.Equal((byte)5, set.Duration);
    }

    [Fact]
    public async Task WhenTheMultilevelVersionIsUnknown_ThenTheSetIsEncodedInTheLatestVersionWithTheDuration()
    {
        // Arrange
        var node = SimulatedNodes.BinarySwitch(20).On<SwitchMultilevelSet>(_ => null);
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act
        await controller.Nodes[20].Endpoints[0].SwitchMultilevel.SetAsync(42, duration: 5).WaitAsync(TestTimeouts.Default);

        // Assert
        var set = Assert.IsType<SwitchMultilevelSet>(simulator.Nodes[20].Received[0].Command);
        Assert.Equal(42, set.Value);
        Assert.Equal((byte)5, set.Duration);
    }

    [Fact]
    public async Task WhenAMultilevelLevelChangeStartsWithoutAStartLevel_ThenIgnoreStartLevelIsSet()
    {
        // Arrange
        var node = SimulatedNodes.BinarySwitch(20).On<SwitchMultilevelStartLevelChange>(_ => null);
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act
        await controller.Nodes[20].Endpoints[0].SwitchMultilevel.StartLevelChangeAsync(up: true).WaitAsync(TestTimeouts.Default);

        // Assert
        var change = Assert.IsType<SwitchMultilevelStartLevelChange>(simulator.Nodes[20].Received[0].Command);
        Assert.True(change.IgnoreStartLevel);
        Assert.Equal(SwitchMultilevelUpDown.Up, change.UpDown);
    }

    [Fact]
    public async Task WhenAMultilevelLevelChangeStartsDownAtALevel_ThenTheStartLevelIsSent()
    {
        // Arrange
        var node = SimulatedNodes.BinarySwitch(20).On<SwitchMultilevelStartLevelChange>(_ => null);
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act
        await controller.Nodes[20].Endpoints[0].SwitchMultilevel.StartLevelChangeAsync(up: false, startLevel: 60).WaitAsync(TestTimeouts.Default);

        // Assert
        var change = Assert.IsType<SwitchMultilevelStartLevelChange>(simulator.Nodes[20].Received[0].Command);
        Assert.False(change.IgnoreStartLevel);
        Assert.Equal(SwitchMultilevelUpDown.Down, change.UpDown);
        Assert.Equal(60, change.StartLevel);
    }

    [Fact]
    public async Task WhenTheMultilevelSupportedReportIsReadFromAReportedVersion2_ThenTheEncoderRejectsItBeforeSending()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var endpoint = controller.Nodes[20].Endpoints[0];
        await ApiTestState.SetVersionAsync(controller, endpoint, ZWaveCommandClassId.SwitchMultilevel, 2);

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => endpoint.SwitchMultilevel.GetSupportedAsync());
        Assert.Empty(simulator.Nodes[20].Received);
    }

    [Fact]
    public async Task WhenTheMultilevelSupportedReportIsReadWithAnUnknownVersion_ThenTheGetIsSentInTheLatestVersion()
    {
        // Arrange
        var node = SimulatedNodes.BinarySwitch(20).On<SwitchMultilevelSupportedGet>(_ => new SwitchMultilevelSupportedReport
        {
            PrimarySwitchType = 0x02, SecondarySwitchType = 0
        });
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act
        var report = await controller.Nodes[20].Endpoints[0].SwitchMultilevel.GetSupportedAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(0x02, report.PrimarySwitchType);
        Assert.IsType<SwitchMultilevelSupportedGet>(Assert.Single(simulator.Nodes[20].Received).Command);
    }

    [Fact]
    public async Task WhenTheWakeUpIntervalIsSet_ThenTheSetCarriesTheSecondsAndTheNodeId()
    {
        // Arrange
        var node = SimulatedNodes.SleepingSensor(21).On<WakeUpIntervalSet>(_ => null);
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        simulator.WakeUp(21);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[21].Status == ZWaveNodeStatus.Awake);

        // Act
        await controller.Nodes[21].Endpoints[0].WakeUp.SetIntervalAsync(1800, SimulatedController.OwnNodeId).WaitAsync(TestTimeouts.Default);

        // Assert
        var set = Assert.IsType<WakeUpIntervalSet>(simulator.Nodes[21].Received[0].Command);
        Assert.Equal(1800u, set.Seconds);
        Assert.Equal(SimulatedController.OwnNodeId, set.NodeId);
    }

    [Fact]
    public async Task WhenTheEndpointHasWakeUpCapabilityReports_ThenTheApiReturnsThem()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var endpoint = controller.Nodes[21].Endpoints[0];
        var interval = new WakeUpIntervalReport { Seconds = 3600, NodeId = SimulatedController.OwnNodeId };
        var capabilities = new WakeUpIntervalCapabilitiesReport { MinimumWakeUpIntervalSeconds = 300, MaximumWakeUpIntervalSeconds = 86400, DefaultWakeUpIntervalSeconds = 3600, WakeUpIntervalStepSeconds = 60 };
        Assert.Null(endpoint.WakeUp.Interval);

        // Act
        await ApiTestState.SetCapabilityReportsAsync(controller, endpoint, interval, capabilities);

        // Assert
        Assert.Same(interval, endpoint.WakeUp.Interval);
        Assert.Same(capabilities, endpoint.WakeUp.IntervalCapabilities);
        Assert.Null(endpoint.SwitchMultilevel.Supported);
        Assert.Equal(new IZWaveCommand[] { interval, capabilities }, endpoint.CapabilityReports);
    }

    [Fact]
    public async Task WhenACommandClassIsNotSupported_ThenTheApiStillSendsAndReportsItAsUnsupported()
    {
        // Arrange
        var node = SimulatedNodes.BinarySwitch(20).On<BasicGet>(_ => new BasicReport { CurrentValue = 0xFF });
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var basic = controller.Nodes[20].Endpoints[0].Basic;

        // Act
        var report = await basic.GetAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal((byte)99, report.CurrentLevel);
        Assert.False(basic.IsSupported);
        Assert.Equal(0, basic.Version);
        Assert.Equal(ZWaveCommandClassId.Basic, basic.CommandClass);
        Assert.Same(basic, controller.Nodes[20].Endpoints[0].Basic);
    }
}
