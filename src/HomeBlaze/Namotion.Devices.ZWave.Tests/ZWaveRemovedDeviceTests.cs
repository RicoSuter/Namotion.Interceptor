using Namotion.Devices.ZWave.Tests.Testing;
using Namotion.Interceptor;
using Namotion.Interceptor.Testing;
using Namotion.ZWave.SerialApi;
using Namotion.ZWave.Tests.Testing.Simulation;
using Namotion.ZWave.Transport;
using static Namotion.Devices.ZWave.Tests.Testing.ZWaveHubWaits;

namespace Namotion.Devices.ZWave.Tests;

/// <summary>A device the hub removed must neither reach the node that has its node ID now nor change its configuration.</summary>
public class ZWaveRemovedDeviceTests
{
    private const uint SecondHomeId = 0x0BADF00D;
    private const string Device20RemovedMessage = "Device 20 is no longer part of the hub.";
    private const string Device21RemovedMessage = "Device 21 is no longer part of the hub.";

    [Fact]
    public async Task WhenAnotherStickHasANodeWithTheSameId_ThenNoRequestOfTheOldDeviceReachesIt()
    {
        // Arrange
        var sticks = new TwoSticks();
        var hub = ZWaveTestHost.CreateHub(sticks.First, configure: hub => hub.TransportFactory = _ => sticks.Current);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        var component = await WaitForSwitchAsync(hub, 20, 0);
        var device = hub.Devices[20];
        await sticks.ReplaceAsync(hub);
        var frames = sticks.Second.CountFramesTo(20);
        Func<Task>[] requests =
        [
            () => component.TurnOnAsync(CancellationToken.None),
            () => device.SetConfigurationParameterAsync(1, 5, 1, CancellationToken.None),
            () => device.ReinterviewAsync(CancellationToken.None),
            () => device.RefreshAsync(CancellationToken.None),
            () => device.PingAsync(CancellationToken.None)
        ];

        // Act
        var exceptions = new List<Exception>();
        foreach (var request in requests)
        {
            exceptions.Add(await Record.ExceptionAsync(() => request().WaitAsync(TestTimeouts.Default)));
        }

        // Sent after everything the old device would have queued for the node.
        await hub.Devices[20].PingAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.All(exceptions, exception => Assert.Equal(Device20RemovedMessage, Assert.IsType<InvalidOperationException>(exception).Message));
        Assert.Equal(frames + 1, sticks.Second.CountFramesTo(20));
        Assert.True(hub.Devices[20].IsConnected);
        Assert.False(device.IsConnected);
        Assert.False(device.Ping_IsEnabled);
        Assert.False(device.Refresh_IsEnabled);
        Assert.False(device.Reinterview_IsEnabled);
        Assert.False(device.SetConfigurationParameter_IsEnabled);
    }

    [Fact]
    public async Task WhenTheStickIsReplacedWhileARequestOfTheOldDeviceStarts_ThenItDoesNotReachTheNewNode()
    {
        // Arrange
        var sticks = new TwoSticks();
        var hold = new ReadHold(property => property.Subject is ZWaveHub && property.Name == nameof(ZWaveHub.Devices));
        var host = ZWaveTestHost.Create(
            sticks.First,
            configure: hub => hub.TransportFactory = _ => sticks.Current,
            configureContext: context => context.WithService(() => hold, _ => false));
        var hub = host.Hub!;
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForSwitchAsync(hub, 20, 0);
        var device = hub.Devices[20];

        // Act: the request goes on with the devices it read before the stick was replaced, which contain its own.
        var request = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() =>
        {
            hold.Arm();
            return device.SetConfigurationParameterAsync(1, 5, 1, CancellationToken.None);
        });
        await hold.Entered.Task.WaitAsync(TestTimeouts.Default);
        await sticks.ReplaceAsync(hub);
        var frames = sticks.Second.CountFramesTo(20);
        hold.Release.SetResult();

        // Assert
        await Assert.ThrowsAsync<ObjectDisposedException>(() => request.WaitAsync(TestTimeouts.Default));
        Assert.Equal(frames, sticks.Second.CountFramesTo(20));
    }

    [Fact]
    public async Task WhenAnotherStickHasANodeWithTheSameId_ThenTheOldDeviceNeitherShowsNorChangesItsConfiguration()
    {
        // Arrange: the first stick belongs to another network than the configured one, and the second one to it.
        var sticks = new TwoSticks();
        var configurations = new Dictionary<int, ZWaveDeviceConfiguration> { [20] = new() { Name = "Plug" } };
        var host = ZWaveTestHost.Create(sticks.First, configure: hub =>
        {
            hub.TransportFactory = _ => sticks.Current;
            hub.HomeId = SecondHomeId;
            hub.DeviceConfigurations = configurations;
        });
        var hub = host.Hub!;
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForSwitchAsync(hub, 20, 0);
        var device = hub.Devices[20];
        await sticks.ReplaceAsync(hub);

        // Act
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => device.UpdateConfigurationAsync("Old device", isHidden: false, CancellationToken.None).WaitAsync(TestTimeouts.Default));

        // Assert
        Assert.Equal(Device20RemovedMessage, exception.Message);
        Assert.Same(configurations, hub.DeviceConfigurations);
        Assert.Equal(0, host.WriteCount);
        Assert.Equal("Plug", hub.Devices[20].Title);
        Assert.Equal("ZW090 (20)", device.Title);
        Assert.Null(device.Configuration);
    }

    [Fact]
    public async Task WhenTheConfiguredStickReplacesAnotherOneWhileADeviceSavesItsConfiguration_ThenNothingIsChanged()
    {
        // Arrange: the first stick belongs to another network than the configured one, and the second one to it.
        var sticks = new TwoSticks();
        var configurations = new Dictionary<int, ZWaveDeviceConfiguration> { [20] = new() { Name = "Plug" } };
        var hold = new ReadHold(property => property.Subject is ZWaveHub && property.Name is nameof(ZWaveHub.Devices) or nameof(ZWaveHub.ConnectedHomeId));
        var host = ZWaveTestHost.Create(
            sticks.First,
            configure: hub =>
            {
                hub.TransportFactory = _ => sticks.Current;
                hub.HomeId = SecondHomeId;
                hub.DeviceConfigurations = configurations;
            },
            configureContext: context => context.WithService(() => hold, _ => false));
        var hub = host.Hub!;
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForSwitchAsync(hub, 20, 0);
        var device = hub.Devices[20];

        // Act: the first check of the save goes on with what it read before the stick was replaced, the second one does not.
        var save = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() =>
        {
            hold.Arm();
            return (Task)device.UpdateConfigurationAsync("Old device", isHidden: false, CancellationToken.None);
        });
        await hold.Entered.Task.WaitAsync(TestTimeouts.Default);
        await sticks.ReplaceAsync(hub);
        hold.Release.SetResult();

        // Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() => save.WaitAsync(TestTimeouts.Default));
        Assert.Same(configurations, hub.DeviceConfigurations);
        Assert.Equal(0, host.WriteCount);
        Assert.Equal("Plug", hub.Devices[20].Title);
    }

    [Fact]
    public async Task WhenADeviceLeavesTheHubWhileItWaitsToSaveItsConfiguration_ThenNothingIsChanged()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20), SimulatedNodes.BinarySwitch(21));
        var host = ZWaveTestHost.Create(simulator, configure: hub => hub.HomeId = SimulatedController.HomeId);
        var writeGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.WriteGate = writeGate;
        var hub = host.Hub!;
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForSwitchAsync(hub, 21, 0);
        var firstSave = hub.Devices[20].UpdateConfigurationAsync("Plug", isHidden: false, CancellationToken.None);
        await host.WriteStarted.Task.WaitAsync(TestTimeouts.Default);

        // Act
        var secondSave = hub.Devices[21].UpdateConfigurationAsync("Lamp", isHidden: false, CancellationToken.None);
        simulator.SetNetworkNodes(20);
        await hub.ReconnectAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => !hub.Devices.ContainsKey(21));
        writeGate.SetResult();
        await firstSave.WaitAsync(TestTimeouts.Default);

        // Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => secondSave.WaitAsync(TestTimeouts.Default));
        Assert.Equal(Device21RemovedMessage, exception.Message);
        Assert.Equal([20], hub.DeviceConfigurations.Keys);
        Assert.Equal(1, host.WriteCount);
    }

    [Fact]
    public async Task WhenADeviceWasHidden_ThenItsParameterIsNotSent()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20), SimulatedNodes.BinarySwitch(21));
        var hub = ZWaveTestHost.CreateHub(simulator, configure: hub => hub.HomeId = SimulatedController.HomeId);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForSwitchAsync(hub, 21, 0);
        var device = hub.Devices[21];
        await device.UpdateConfigurationAsync(null, isHidden: true, CancellationToken.None).WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => !hub.Devices.ContainsKey(21) && hub.IsConnected);
        var frames = simulator.CountFramesTo(21);

        // Act
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => device.SetConfigurationParameterAsync(1, 5, 1, CancellationToken.None).WaitAsync(TestTimeouts.Default));

        // Assert
        Assert.Equal(Device21RemovedMessage, exception.Message);
        Assert.Equal(frames, simulator.CountFramesTo(21));
        Assert.False(device.SetConfigurationParameter_IsEnabled);
    }

    /// <summary>Two sticks of different networks, each with a switch with node ID 20.</summary>
    private sealed class TwoSticks
    {
        private volatile IZWaveTransport _current;

        public TwoSticks()
        {
            Second.Stick.SetResponse(FunctionId.GetControllerId, 0x0B, 0xAD, 0xF0, 0x0D, SimulatedController.OwnNodeId);
            _current = First;
        }

        public SimulatedController First { get; } = new(SimulatedNodes.BinarySwitch(20));

        public SimulatedController Second { get; } = new(SimulatedNodes.BinarySwitch(20));

        public IZWaveTransport Current => _current;

        /// <summary>Replaces the first stick by the second one, and waits until the new device's values are read.</summary>
        public async Task ReplaceAsync(ZWaveHub hub)
        {
            var device = hub.Devices[20];
            _current = Second;
            await hub.ReconnectAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
            await AsyncTestHelpers.WaitUntilAsync(() => hub.Devices.TryGetValue(20, out var current) && !ReferenceEquals(current, device));
            await WaitForSwitchAsync(hub, 20, 0);
        }
    }
}
