using Namotion.Devices.ZWave.Tests.Testing;
using Namotion.Interceptor.Testing;
using Namotion.ZWave;
using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.Tests.Testing.Simulation;

namespace Namotion.Devices.ZWave.Tests;

/// <summary>The operations of the actuator components against the simulator: what they send, and the read-back.</summary>
public class ZWaveOperationTests
{
    [Fact]
    public async Task WhenABasicSwitchIsTurnedOnAndOff_ThenBasicSetsTheLastLevelAndZeroAndReadsBack()
    {
        // Arrange
        var simulator = new SimulatedController(TestNodes.BasicOnly(20, isMultilevel: false));
        var hub = ZWaveTestHost.CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        ZWaveSwitch? found = null;
        await AsyncTestHelpers.WaitUntilAsync(() =>
            hub.Devices.TryGetValue(20, out var device) && device.Switches.TryGetValue(0, out found) && found.IsOn is not null);
        var component = found!;
        var isOnAfterConnect = component.IsOn;
        var commandsAfterConnect = GetCommands(simulator, 20);

        // Act
        await component.TurnOnAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        var commandsAfterTurnOn = GetCommands(simulator, 20);
        await AsyncTestHelpers.WaitUntilAsync(() => component.IsOn == true);
        await component.TurnOffAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.False(isOnAfterConnect);
        Assert.Single(commandsAfterConnect, command => command is BasicGet);
        Assert.Equal(ZWaveCommandClassId.Basic, component.Source);
        Assert.Equal(0xFF, Assert.IsType<BasicSet>(commandsAfterTurnOn[^2]).Value);
        Assert.IsType<BasicGet>(commandsAfterTurnOn[^1]);
        var commands = GetCommands(simulator, 20);
        Assert.Equal(0, Assert.IsType<BasicSet>(commands[^2]).Value);
        Assert.IsType<BasicGet>(commands[^1]);
        await AsyncTestHelpers.WaitUntilAsync(() => component.IsOn == false);
    }

    [Fact]
    public async Task WhenABasicDimmerIsTurnedOnAndDimmed_ThenBasicSetsTheLastLevelAndTheBrightnessLevel()
    {
        // Arrange
        var simulator = new SimulatedController(TestNodes.BasicOnly(21, isMultilevel: true));
        var hub = ZWaveTestHost.CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        var component = await WaitForDimmerAsync(hub, 21);
        var isOnAfterConnect = component.IsOn;
        var brightnessAfterConnect = component.Brightness;

        // Act
        await component.TurnOnAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        var turnOn = GetCommands(simulator, 21)[^2];
        await component.SetBrightnessAsync(0.5m, CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.False(isOnAfterConnect);
        Assert.Equal(0m, brightnessAfterConnect);
        Assert.Equal(ZWaveCommandClassId.Basic, component.Source);
        Assert.Equal(0xFF, Assert.IsType<BasicSet>(turnOn).Value);
        var commands = GetCommands(simulator, 21);
        Assert.Equal(50, Assert.IsType<BasicSet>(commands[^2]).Value);
        Assert.IsType<BasicGet>(commands[^1]);
        await AsyncTestHelpers.WaitUntilAsync(() => component.Brightness == 0.5051m && component.IsOn == true);
    }

    [Fact]
    public async Task WhenADimmerIsTurnedOnAndItsBrightnessIsSetToZero_ThenMultilevelSwitchSetsTheLastLevelAndZero()
    {
        // Arrange
        var simulator = new SimulatedController(TestNodes.Dimmer(22));
        var hub = ZWaveTestHost.CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        var component = await WaitForDimmerAsync(hub, 22);

        // Act
        await component.TurnOnAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        var turnOn = GetCommands(simulator, 22)[^2];
        await AsyncTestHelpers.WaitUntilAsync(() => component.IsOn == true);
        await component.SetBrightnessAsync(0m, CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(ZWaveCommandClassId.SwitchMultilevel, component.Source);
        Assert.Equal(0xFF, Assert.IsType<SwitchMultilevelSet>(turnOn).Value);
        var commands = GetCommands(simulator, 22);
        Assert.Equal(0, Assert.IsType<SwitchMultilevelSet>(commands[^2]).Value);
        Assert.IsType<SwitchMultilevelGet>(commands[^1]);
        await AsyncTestHelpers.WaitUntilAsync(() => component.IsOn == false && component.Brightness == 0m);
    }

    [Fact]
    public async Task WhenARollerShutterIsOpenedAndClosed_ThenItsLevelIsSetToNinetyNineAndZero()
    {
        // Arrange
        var simulator = new SimulatedController(TestNodes.RollerShutter(23));
        var hub = ZWaveTestHost.CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        var component = await WaitForRollerShutterAsync(hub, 23);

        // Act
        await component.OpenAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        var open = GetCommands(simulator, 23)[^2];
        await AsyncTestHelpers.WaitUntilAsync(() => component.Position == 0m);
        await component.CloseAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(99, Assert.IsType<SwitchMultilevelSet>(open).Value);
        var commands = GetCommands(simulator, 23);
        Assert.Equal(0, Assert.IsType<SwitchMultilevelSet>(commands[^2]).Value);
        Assert.IsType<SwitchMultilevelGet>(commands[^1]);
        await AsyncTestHelpers.WaitUntilAsync(() => component.Position == 1m);
        Assert.Null(component.ShutterState);
    }

    [Fact]
    public async Task WhenARollerShutterIsStopped_ThenTheLevelChangeIsStoppedAndTheLevelIsReadBack()
    {
        // Arrange
        var simulator = new SimulatedController(TestNodes.RollerShutter(23));
        var hub = ZWaveTestHost.CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        var component = await WaitForRollerShutterAsync(hub, 23);

        // Act
        await component.StopAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        var commands = GetCommands(simulator, 23);
        Assert.IsType<SwitchMultilevelStopLevelChange>(commands[^2]);
        Assert.IsType<SwitchMultilevelGet>(commands[^1]);
    }

    [Fact]
    public async Task WhenARollerShutterPositionIsSet_ThenTheLevelIsTheOpenShareOfNinetyNine()
    {
        // Arrange
        var simulator = new SimulatedController(TestNodes.RollerShutter(23));
        var hub = ZWaveTestHost.CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        var component = await WaitForRollerShutterAsync(hub, 23);

        // Act
        await component.SetPositionAsync(0.25m, CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        var commands = GetCommands(simulator, 23);
        Assert.Equal(74, Assert.IsType<SwitchMultilevelSet>(commands[^2]).Value);
        Assert.IsType<SwitchMultilevelGet>(commands[^1]);
        await AsyncTestHelpers.WaitUntilAsync(() => component.Position == 0.2525m);
        Assert.Equal(ZWaveCommandClassId.SwitchMultilevel, component.Source);
    }

    private static IZWaveCommand[] GetCommands(SimulatedController simulator, byte nodeId) =>
        [.. simulator.Nodes[nodeId].Received.Select(item => item.Command)];

    private static async Task<ZWaveDimmer> WaitForDimmerAsync(ZWaveHub hub, int nodeId)
    {
        ZWaveDimmer? component = null;
        await AsyncTestHelpers.WaitUntilAsync(() =>
            hub.Devices.TryGetValue(nodeId, out var device) && device.Dimmers.TryGetValue(0, out component) && component.IsOn is not null);
        return component!;
    }

    private static async Task<ZWaveRollerShutter> WaitForRollerShutterAsync(ZWaveHub hub, int nodeId)
    {
        ZWaveRollerShutter? component = null;
        await AsyncTestHelpers.WaitUntilAsync(() =>
            hub.Devices.TryGetValue(nodeId, out var device) && device.RollerShutters.TryGetValue(0, out component) && component.Position is not null);
        return component!;
    }
}
