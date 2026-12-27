using System.Reactive.Concurrency;
using System.Reactive.Disposables;
using HomeBlaze.Abstractions;
using Namotion.Devices.ZWave.Tests.Testing;
using Namotion.Interceptor;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;
using Namotion.ZWave;
using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.SerialApi;
using Namotion.ZWave.Tests.Testing.Simulation;
using Namotion.ZWave.Transport;
using static Namotion.Devices.ZWave.Tests.Testing.ZWaveHubWaits;

namespace Namotion.Devices.ZWave.Tests;

public class ZWaveHubConnectionTests
{
    private const string EndpointNotAvailableMessage = "Endpoint 2 of node 22 is not available: a reinterview set it aside, or the node no longer has it.";

    [Fact]
    public async Task WhenASwitchIsTurnedOn_ThenTheSetIsSentAndTheValueIsReadBack()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var hub = ZWaveTestHost.CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        var component = await WaitForSwitchAsync(hub, 20, 0);

        // Act
        await component.TurnOnAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        var commands = simulator.Nodes[20].Received.Select(item => item.Command).ToList();
        Assert.Equal(SwitchBinaryTargetValue.On, Assert.IsType<SwitchBinarySet>(commands[^2]).TargetValue);
        Assert.IsType<SwitchBinaryGet>(commands[^1]);
        await AsyncTestHelpers.WaitUntilAsync(() => component.IsOn == true);
    }

    [Fact]
    public async Task WhenTheLifelineHasTheController_ThenASetIsNotReadBack()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.ZWavePlusSwitchWithLifeline(20, 5, SimulatedController.OwnNodeId));
        var hub = ZWaveTestHost.CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        var component = await WaitForSwitchAsync(hub, 20, 0);

        // Act
        await component.TurnOnAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.IsType<SwitchBinarySet>(simulator.Nodes[20].Received[^1].Command);
        Assert.False(hub.Devices[20].IsLifelineMissing);
    }

    [Fact]
    public async Task WhenTheLifelineMissesTheControllerAndIsNotConfigured_ThenTheDeviceShowsTheHint()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.ZWavePlusSwitchWithLifeline(20, 5));
        var hub = ZWaveTestHost.CreateHub(simulator, configure: hub => hub.ConfigureLifeline = false);

        // Act
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForSwitchAsync(hub, 20, 0);

        // Assert
        Assert.True(hub.Devices[20].IsLifelineMissing);
        Assert.Equal(1, hub.LifelineMissingDeviceCount);
    }

    [Fact]
    public async Task WhenTheStickReconnects_ThenTheDeviceAndItsComponentsAreKeptAndRebound()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var hub = ZWaveTestHost.CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        var component = await WaitForSwitchAsync(hub, 20, 0);
        var device = hub.Devices[20];

        // Act
        simulator.Stick.Disconnect();
        await AsyncTestHelpers.WaitUntilAsync(() => !hub.IsConnected);
        var isDeviceConnectedWhileDisconnected = device.IsConnected;
        var valueWhileDisconnected = component.IsOn;
        await simulator.Time.WaitForTimerAsync(ZWaveHub.InitialReconnectDelay);
        simulator.Time.Advance(ZWaveHub.InitialReconnectDelay);
        await AsyncTestHelpers.WaitUntilAsync(() => hub.IsConnected && device.InterviewOutcome == ZWaveInterviewOutcome.Complete);
        await component.TurnOnAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        await device.SetConfigurationParameterAsync(1, 5, 1, CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.True(device.SetConfigurationParameter_IsEnabled);
        Assert.Contains(simulator.Nodes[20].Received, item => item.Command is ConfigurationSet);
        Assert.False(isDeviceConnectedWhileDisconnected);
        Assert.False(valueWhileDisconnected);
        Assert.Same(device, hub.Devices[20]);
        Assert.Same(component, device.Switches[0]);
        await AsyncTestHelpers.WaitUntilAsync(() => component.IsOn == true);
    }

    [Fact]
    public async Task WhenAThermostatIsReadAndTheStickReconnects_ThenItsModeEntryIsKeptAndReadAgain()
    {
        // Arrange
        var simulator = new SimulatedController(TestNodes.Thermostat(23));
        var hub = ZWaveTestHost.CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        // An entry is added before its value is applied, so the wait is for the value.
        var entry = await WaitForAsync(hub, 23, device => device.Values.GetValueOrDefault("0-ThermostatMode-Mode") is { Text: not null } candidate ? candidate : null);
        var device = hub.Devices[23];
        var textBeforeReconnect = entry.Text;

        // Act
        simulator.Stick.Disconnect();
        await AsyncTestHelpers.WaitUntilAsync(() => !hub.IsConnected);
        simulator.Nodes[23].On<ThermostatModeGet>(_ => new ThermostatModeReport { Mode = ThermostatModeMode.Cool });
        await simulator.Time.WaitForTimerAsync(ZWaveHub.InitialReconnectDelay);
        simulator.Time.Advance(ZWaveHub.InitialReconnectDelay);
        await AsyncTestHelpers.WaitUntilAsync(() => hub.IsConnected && entry is { Value: 2m, Text: "Cool" }, () => $"{entry.Value} {entry.Text}");

        // Assert
        Assert.Equal("Heat", textBeforeReconnect);
        Assert.Same(device, hub.Devices[23]);
        Assert.Same(entry, device.Values["0-ThermostatMode-Mode"]);
    }

    [Fact]
    public async Task WhenTheHubRestartsWithItsNodeCache_ThenTheDeviceIsRestoredWithoutAnInterview()
    {
        // Arrange
        var dataDirectory = Directory.CreateTempSubdirectory("zwave-devices-tests-");
        try
        {
            var first = new SimulatedController(SimulatedNodes.BinarySwitch(20));
            var firstHub = ZWaveTestHost.CreateHub(first, dataDirectory.FullName);
            await using (await ZWaveTestHost.StartAsync(firstHub))
            {
                await WaitForSwitchAsync(firstHub, 20, 0);
            }

            var second = new SimulatedController(SimulatedNodes.BinarySwitch(20));
            var hub = ZWaveTestHost.CreateHub(second, dataDirectory.FullName, ZWaveTestHost.RestartedFrom(firstHub));

            // Act
            await using var running = await ZWaveTestHost.StartAsync(hub);
            await WaitForSwitchAsync(hub, 20, 0);

            // Assert
            Assert.Equal(TestSubjectDataDirectories.DataDirectoryId, hub.DataDirectoryId);
            Assert.True(File.Exists(Path.Combine(
                dataDirectory.FullName, "Subjects", TestSubjectDataDirectories.DataDirectoryId, "NodeCache", $"{SimulatedController.HomeId:X8}.json")));
            Assert.Equal("ZW090 (20)", hub.Devices[20].Title);
            Assert.DoesNotContain(second.Nodes[20].Received, item => item.Command is ManufacturerSpecificGet or VersionGet or VersionCommandClassGet);
            Assert.DoesNotContain(second.Stick.ReceivedDataFrames, frame => frame.Function == FunctionId.RequestNodeInfo);
        }
        finally
        {
            dataDirectory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task WhenTheHubIsNotConfigured_ThenItRequestsNoDataFolder()
    {
        // Arrange
        var dataDirectory = Directory.CreateTempSubdirectory("zwave-devices-tests-");
        try
        {
            var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
            var hub = ZWaveTestHost.CreateHub(simulator, dataDirectory.FullName, hub => hub.PortName = null);

            // Act
            await using var running = await ZWaveTestHost.StartAsync(hub);
            await AsyncTestHelpers.WaitUntilAsync(() => hub.Status == ServiceStatus.Error);

            // Assert
            Assert.Null(hub.DataDirectoryId);
            Assert.Empty(dataDirectory.EnumerateFileSystemInfos());
        }
        finally
        {
            dataDirectory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task WhenTheConnectFails_ThenTheHubRequestsNoDataFolder()
    {
        // Arrange
        var dataDirectory = Directory.CreateTempSubdirectory("zwave-devices-tests-");
        try
        {
            var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
            var failingTransport = new FailingTransport();
            var hub = ZWaveTestHost.CreateHub(simulator, dataDirectory.FullName, hub => hub.TransportFactory = _ => failingTransport);

            // Act
            await using var running = await ZWaveTestHost.StartAsync(hub);
            await simulator.Time.WaitForTimerAsync(ZWaveHub.GetReconnectDelay(1));

            // Assert
            Assert.Equal(ServiceStatus.Error, hub.Status);
            Assert.Null(hub.DataDirectoryId);
            Assert.Empty(dataDirectory.EnumerateFileSystemInfos());
        }
        finally
        {
            dataDirectory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task WhenTheDataFolderCannotBeGotten_ThenTheHubConnectsWithoutTheNodeCache()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var dataDirectories = new TestSubjectDataDirectories(Path.GetTempPath()) { Failure = new InvalidOperationException("The data folder id is a duplicate.") };
        var logger = new RecordingLogger<ZWaveHub>();
        var hub = ZWaveTestHost.Create(
            simulator,
            configure: hub => hub.DataDirectoryId = TestSubjectDataDirectories.DataDirectoryId,
            logger: logger,
            configureContext: context => context.AddService<ISubjectDataDirectoryProvider>(dataDirectories)).Hub!;

        // Act
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForSwitchAsync(hub, 20, 0);

        // Assert
        Assert.True(hub.IsConnected);
        Assert.Equal(ServiceStatus.Running, hub.Status);
        Assert.Contains(logger.Warnings, warning => warning.Contains("data folder", StringComparison.Ordinal) && warning.Contains("node cache", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenTheHubStopsWhileItsDataFolderIsPending_ThenItStops()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var dataDirectories = new TestSubjectDataDirectories(Path.GetTempPath(), neverCompletes: true);
        var hub = ZWaveTestHost.Create(
            simulator,
            configure: hub => hub.DataDirectoryId = TestSubjectDataDirectories.DataDirectoryId,
            configureContext: context => context.AddService<ISubjectDataDirectoryProvider>(dataDirectories)).Hub!;
        var running = await ZWaveTestHost.StartAsync(hub);
        await dataDirectories.Requested.Task.WaitAsync(TestTimeouts.Default);

        // Act
        await running.DisposeAsync();

        // Assert
        Assert.Equal(ServiceStatus.Stopped, hub.Status);
    }

    [Fact]
    public async Task WhenAButtonIsPressedWhileTheDevicesAreBound_ThenThePressIsNotLost()
    {
        // Arrange
        var dataDirectory = Directory.CreateTempSubdirectory("zwave-devices-tests-");
        try
        {
            var first = new SimulatedController(TestNodes.SceneSwitch(40));
            var firstHub = ZWaveTestHost.CreateHub(first, dataDirectory.FullName);
            await using (await ZWaveTestHost.StartAsync(firstHub))
            {
                await AsyncTestHelpers.WaitUntilAsync(() => firstHub.Devices.TryGetValue(40, out var device) && device.Buttons.ContainsKey(1));
            }

            var simulator = new SimulatedController(TestNodes.SceneSwitch(40));
            var hub = ZWaveTestHost.CreateHub(simulator, dataDirectory.FullName, ZWaveTestHost.RestartedFrom(firstHub));
            hub.DevicesBound = controller =>
            {
                // The SDK marks the restored node alive from the press before it raises the press.
                simulator.SendCommand(40, TestNodes.ScenePressedOnce(7));
                SpinWait.SpinUntil(() => controller.Nodes[40].Status == ZWaveNodeStatus.Alive, TestTimeouts.Default);
            };

            // Act
            await using var running = await ZWaveTestHost.StartAsync(hub);

            // Assert
            await AsyncTestHelpers.WaitUntilAsync(() =>
                hub.Devices.TryGetValue(40, out var device) && device.Buttons.TryGetValue(1, out var button) && button.LastUpdated is not null);
            Assert.Equal(ZWaveNodeStatus.Alive, hub.Devices[40].Status);
        }
        finally
        {
            dataDirectory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task WhenAButtonIsPressedWhileTheHubWritesTheAdoptedHomeId_ThenThePressIsNotLost()
    {
        // Arrange
        var dataDirectory = Directory.CreateTempSubdirectory("zwave-devices-tests-");
        try
        {
            var first = new SimulatedController(TestNodes.SceneSwitch(40));
            var firstHub = ZWaveTestHost.CreateHub(first, dataDirectory.FullName);
            await using (await ZWaveTestHost.StartAsync(firstHub))
            {
                await AsyncTestHelpers.WaitUntilAsync(() => firstHub.Devices.TryGetValue(40, out var device) && device.Buttons.ContainsKey(1));
            }

            // The second hub has no home ID either, so it adopts the stick's again and holds in the write of it.
            var simulator = new SimulatedController(TestNodes.SceneSwitch(40));
            var host = ZWaveTestHost.Create(simulator, dataDirectory.FullName, hub => hub.DataDirectoryId = firstHub.DataDirectoryId);
            var writeGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            host.WriteGate = writeGate;
            var hub = host.Hub!;
            await using var running = await ZWaveTestHost.StartAsync(hub);

            // Released before the hub stops, as the write does not observe the stop.
            using var releaseWrite = Disposable.Create(() => writeGate.TrySetResult());
            await host.WriteStarted.Task.WaitAsync(TestTimeouts.Default);

            // Act
            simulator.SendCommand(40, TestNodes.ScenePressedOnce(7));

            // Assert
            await AsyncTestHelpers.WaitUntilAsync(() =>
                hub.Devices.TryGetValue(40, out var device) && device.Buttons.TryGetValue(1, out var button) && button.LastUpdated is not null);
            writeGate.SetResult();
            await AsyncTestHelpers.WaitUntilAsync(() => hub.HomeId == SimulatedController.HomeId && hub.IsConnected);
        }
        finally
        {
            dataDirectory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task WhenADeviceIsHidden_ThenItHasNoSubjectAndItsNodeGetsNothing()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20), SimulatedNodes.BinarySwitch(21));
        var hub = ZWaveTestHost.CreateHub(simulator, configure: hub =>
        {
            hub.HomeId = SimulatedController.HomeId;
            hub.DeviceConfigurations = new() { [21] = new ZWaveDeviceConfiguration { IsHidden = true } };
        });

        // Act
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForSwitchAsync(hub, 20, 0);

        // Assert
        Assert.False(hub.Devices.ContainsKey(21));
        Assert.Equal(new[] { 20, 21 }, hub.NetworkNodeIds);
        Assert.Empty(simulator.Nodes[21].Received);
        Assert.DoesNotContain(simulator.Stick.ReceivedDataFrames, frame => frame.Function is FunctionId.SendData or FunctionId.RequestNodeInfo && frame.Payload[0] == 21);
    }

    [Fact]
    public async Task WhenTheStickBelongsToAnotherNetwork_ThenTheConfigurationsAreNotAppliedAndTheMismatchIsReported()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20), SimulatedNodes.BinarySwitch(21));
        var hub = ZWaveTestHost.CreateHub(simulator, configure: hub =>
        {
            hub.HomeId = 0x12345678;
            hub.DeviceConfigurations = new()
            {
                [20] = new ZWaveDeviceConfiguration { Name = "Plug" },
                [21] = new ZWaveDeviceConfiguration { IsHidden = true }
            };
        });

        // Act
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForSwitchAsync(hub, 20, 0);
        await WaitForSwitchAsync(hub, 21, 0);

        // The status is set after its message.
        await AsyncTestHelpers.WaitUntilAsync(() => hub.Status == ServiceStatus.Running);

        // Assert
        Assert.True(hub.IsHomeIdMismatch);
        Assert.NotNull(hub.StatusMessage);
        Assert.Equal(0x12345678u, hub.HomeId);
        Assert.Equal("ZW090 (20)", hub.Devices[20].Title);
        Assert.Equal(2, simulator.CountConnects());
    }

    [Fact]
    public async Task WhenTheStickBelongsToAnotherNetwork_ThenADeviceShowsNoConfigurationAndRefusesToSaveOne()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var configurations = new Dictionary<int, ZWaveDeviceConfiguration> { [20] = new() { Name = "Plug" } };
        var host = ZWaveTestHost.Create(simulator, configure: hub =>
        {
            hub.HomeId = 0x12345678;
            hub.DeviceConfigurations = configurations;
        });
        var hub = host.Hub!;
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForSwitchAsync(hub, 20, 0);
        var device = hub.Devices[20];

        // Act
        var configuration = device.Configuration;
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => device.UpdateConfigurationAsync("Other", isHidden: false, CancellationToken.None).WaitAsync(TestTimeouts.Default));

        // Assert
        Assert.True(hub.IsHomeIdMismatch);
        Assert.Null(configuration);
        Assert.Equal("The stick belongs to another network than the configured one, so the device configuration cannot be changed.", exception.Message);
        Assert.Same(configurations, hub.DeviceConfigurations);
        Assert.Equal(0, host.WriteCount);
    }

    [Fact]
    public async Task WhenTheStickBelongsToAnotherNetworkAndNoDeviceIsHidden_ThenTheHubConnectsOnce()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var hub = ZWaveTestHost.CreateHub(simulator, configure: hub =>
        {
            hub.HomeId = 0x12345678;
            hub.DeviceConfigurations = new() { [20] = new ZWaveDeviceConfiguration { Name = "Plug" } };
        });

        // Act
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForSwitchAsync(hub, 20, 0);
        await hub.Devices[20].PingAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.True(hub.IsHomeIdMismatch);
        Assert.Equal("ZW090 (20)", hub.Devices[20].Title);
        Assert.Equal(1, simulator.CountConnects());
    }

    [Fact]
    public async Task WhenAHiddenDeviceIsShownAgain_ThenTheHubReconnectsAndCreatesItsSubject()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20), SimulatedNodes.BinarySwitch(21));
        var hub = ZWaveTestHost.CreateHub(simulator, configure: hub =>
        {
            hub.HomeId = SimulatedController.HomeId;
            hub.DeviceConfigurations = new() { [21] = new ZWaveDeviceConfiguration { IsHidden = true } };
        });
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForSwitchAsync(hub, 20, 0);
        var device = hub.Devices[20];

        // Act
        await hub.MergeDeviceConfigurationsAsync(new Dictionary<int, ZWaveDeviceConfigurationChange> { [21] = new(null, 0) }, CancellationToken.None).WaitAsync(TestTimeouts.Default);
        await hub.ApplyConfigurationAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        await WaitForSwitchAsync(hub, 21, 0);
        Assert.Equal(2, simulator.CountConnects());
        Assert.Same(device, hub.Devices[20]);
        Assert.False(hub.DeviceConfigurations.ContainsKey(21));
    }

    [Fact]
    public async Task WhenANodeIsIncludedWhileConnectedAndTheHubReconnects_ThenItsDeviceAppearsAndTheOthersAreKept()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20), SimulatedNodes.BinarySwitch(21));
        simulator.SetNetworkNodes(20);
        var hub = ZWaveTestHost.CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        var component = await WaitForSwitchAsync(hub, 20, 0);
        var device = hub.Devices[20];
        simulator.SetNetworkNodes(20, 21);

        // Act
        await hub.ReconnectAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        await WaitForSwitchAsync(hub, 21, 0);
        Assert.Equal(2, simulator.CountConnects());
        Assert.Same(device, hub.Devices[20]);
        Assert.Same(component, device.Switches[0]);
        Assert.Equal([20, 21], hub.NetworkNodeIds);
    }

    [Fact]
    public async Task WhenTheHubReconnectsDuringTheBackoff_ThenItConnectsAtOnce()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var hub = ZWaveTestHost.CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForSwitchAsync(hub, 20, 0);
        simulator.Stick.Disconnect();
        await AsyncTestHelpers.WaitUntilAsync(() => !hub.IsConnected);
        await simulator.Time.WaitForTimerAsync(ZWaveHub.InitialReconnectDelay);

        // Act
        await hub.ReconnectAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => hub.IsConnected && hub.Status == ServiceStatus.Running);
        Assert.Equal(2, simulator.CountConnects());
    }

    [Fact]
    public async Task WhenANodeHasEndpoints_ThenEachEndpointGetsItsSwitchAndOperationsAddressIt()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.MultiChannelSwitch(22));
        var hub = ZWaveTestHost.CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForSwitchAsync(hub, 22, 1);
        var component = await WaitForSwitchAsync(hub, 22, 2);

        // Act
        await component.TurnOnAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.False(hub.Devices[22].Switches.ContainsKey(0));
        var (endpoint, command) = simulator.Nodes[22].Received[^2];
        Assert.Equal(2, endpoint);
        Assert.IsType<SwitchBinarySet>(command);
    }

    [Fact]
    public async Task WhenASleepingNodeWakesUp_ThenItIsInterviewedAndItsValuesAppear()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(30));
        var hub = ZWaveTestHost.CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await AsyncTestHelpers.WaitUntilAsync(() => hub.IsConnected && hub.Devices.ContainsKey(30));

        // Act
        simulator.WakeUp(30);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() =>
            hub.Devices[30].TemperatureSensors.TryGetValue(0, out var sensor) && sensor.Temperature == 21.5m &&
            hub.Devices[30].Battery?.BatteryLevel == 0.87m);
    }

    [Fact]
    public async Task WhenASleepingNodeDoesNotWakeUp_ThenARequestFailsAfterTheWakeUpTimeout()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(30));
        var hub = ZWaveTestHost.CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await AsyncTestHelpers.WaitUntilAsync(() => hub.IsConnected && hub.Devices.ContainsKey(30));

        // Act & Assert
        var request = hub.Devices[30].SetConfigurationParameterAsync(1, 5, 1, CancellationToken.None);
        await simulator.Time.WaitForTimerAsync(ZWaveDevice.WakeUpTimeout);
        simulator.Time.Advance(ZWaveDevice.WakeUpTimeout);
        await Assert.ThrowsAsync<TimeoutException>(() => request.WaitAsync(TestTimeouts.Default));
    }

    [Fact]
    public async Task WhenTheHubReconnectsWhileARequestWaitsForTheWakeUp_ThenTheRequestFailsWithObjectDisposedException()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(30));
        var hub = ZWaveTestHost.CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await AsyncTestHelpers.WaitUntilAsync(() => hub.IsConnected && hub.Devices.ContainsKey(30));
        var request = hub.Devices[30].SetConfigurationParameterAsync(1, 5, 1, CancellationToken.None);
        await simulator.Time.WaitForTimerAsync(ZWaveDevice.WakeUpTimeout);

        // Act
        await hub.ReconnectAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        await Assert.ThrowsAsync<ObjectDisposedException>(() => request.WaitAsync(TestTimeouts.Default));
        await AsyncTestHelpers.WaitUntilAsync(() => simulator.CountConnects() == 2 && hub.IsConnected);
        simulator.WakeUp(30);
        await AsyncTestHelpers.WaitUntilAsync(() => hub.Devices[30].InterviewOutcome == ZWaveInterviewOutcome.Complete);
        Assert.DoesNotContain(simulator.Nodes[30].Received, item => item.Command is ConfigurationSet);
    }

    [Fact]
    public async Task WhenTheStickDisconnectsWhileARequestWaitsForTheWakeUp_ThenTheRequestFailsWithZWaveConnectionException()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(30));
        var hub = ZWaveTestHost.CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await AsyncTestHelpers.WaitUntilAsync(() => hub.IsConnected && hub.Devices.ContainsKey(30));
        var request = hub.Devices[30].SetConfigurationParameterAsync(1, 5, 1, CancellationToken.None);
        await simulator.Time.WaitForTimerAsync(ZWaveDevice.WakeUpTimeout);

        // Act
        simulator.Stick.Disconnect();

        // Assert
        await Assert.ThrowsAsync<ZWaveConnectionException>(() => request.WaitAsync(TestTimeouts.Default));
    }

    [Fact]
    public async Task WhenTheReadBackGetIsNotAnswered_ThenTheOperationSucceeds()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var hub = ZWaveTestHost.CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        var component = await WaitForSwitchAsync(hub, 20, 0);
        var dropped = DroppedAnswer.Of<SwitchBinaryGet>(simulator, simulator.Nodes[20], _ => new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.On });

        // Act
        var operation = component.TurnOnAsync(CancellationToken.None);
        await dropped.AdvancePastReportTimeoutAsync(simulator);

        // Assert
        await operation.WaitAsync(TestTimeouts.Default);
        Assert.IsType<SwitchBinarySet>(simulator.Nodes[20].Received[^2].Command);
        Assert.IsType<SwitchBinaryGet>(simulator.Nodes[20].Received[^1].Command);
    }

    [Fact]
    public async Task WhenTheReadBackFailsWithAnyOtherException_ThenTheOperationSucceeds()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var hub = ZWaveTestHost.CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForSwitchAsync(hub, 20, 0);

        // Act
        var operation = hub.Devices[20].SendAsync(0,
            static (_, _) => Task.CompletedTask,
            static (_, _) => throw new InvalidOperationException("The Get cannot be encoded."),
            CancellationToken.None);

        // Assert
        await operation.WaitAsync(TestTimeouts.Default);
    }

    [Fact]
    public async Task WhenTheCallerCancelsDuringTheReadBack_ThenTheOperationIsCanceled()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var hub = ZWaveTestHost.CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForSwitchAsync(hub, 20, 0);
        using var cancellation = new CancellationTokenSource();
        var readBackStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        // Act
        var operation = hub.Devices[20].SendAsync(0,
            static (_, _) => Task.CompletedTask,
            (_, token) =>
            {
                readBackStarted.SetResult();
                return new TaskCompletionSource().Task.WaitAsync(token);
            },
            cancellation.Token);
        await readBackStarted.Task.WaitAsync(TestTimeouts.Default);
        await cancellation.CancelAsync();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation.WaitAsync(TestTimeouts.Default));
    }

    [Fact]
    public async Task WhenASleepingNodeDoesNotAnswerTheReadBackWithinTheWakeUpTimeout_ThenTheOperationSucceeds()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(30));
        var hub = ZWaveTestHost.CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await AsyncTestHelpers.WaitUntilAsync(() => hub.IsConnected && hub.Devices.ContainsKey(30));

        // Act
        var operation = hub.Devices[30].SendAsync(0,
            static (_, _) => Task.CompletedTask,
            static (_, token) => new TaskCompletionSource().Task.WaitAsync(token),
            CancellationToken.None);
        await simulator.Time.WaitForTimerAsync(ZWaveDevice.WakeUpTimeout);
        simulator.Time.Advance(ZWaveDevice.WakeUpTimeout);

        // Assert
        await operation.WaitAsync(TestTimeouts.Default);
    }

    [Fact]
    public async Task WhenAnEndpointIsGoneWhileTheDeviceIsInterviewedAgain_ThenAnOperationOnItFailsSayingSo()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.MultiChannelSwitch(22));
        var hub = ZWaveTestHost.CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        var component = await WaitForSwitchAsync(hub, 22, 2);
        var device = hub.Devices[22];

        // The node no longer answers its identity, so the interview waits for the report while the endpoints are gone.
        simulator.Nodes[22].On<ManufacturerSpecificGet>(_ => null);
        await device.ReinterviewAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => device.InterviewOutcome == ZWaveInterviewOutcome.InProgress);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => component.TurnOnAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default));
        Assert.Equal(EndpointNotAvailableMessage, exception.Message);
    }

    [Fact]
    public async Task WhenTheNodeNoLongerHasAnEndpointAfterAReinterview_ThenAnOperationOnItFailsSayingSo()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.MultiChannelSwitch(22));
        var hub = ZWaveTestHost.CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        var component = await WaitForSwitchAsync(hub, 22, 2);
        var device = hub.Devices[22];

        simulator.Nodes[22].On<MultiChannelEndPointGet>(_ => new MultiChannelEndPointReport { Identical = false, Dynamic = false, IndividualEndPoints = 1, AggregatedEndPoints = 0 });
        await device.ReinterviewAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => device.InterviewOutcome == ZWaveInterviewOutcome.Complete && !device.Switches.ContainsKey(2));

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => component.TurnOnAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default));
        Assert.Equal(EndpointNotAvailableMessage, exception.Message);
        Assert.DoesNotContain(simulator.Nodes[22].Received, item => item is { Endpoint: 2, Command: SwitchBinarySet });
    }

    [Fact]
    public async Task WhenAReinterviewRemovesTheEndpointOfARunningOperation_ThenItFailsSayingTheEndpointIsNotAvailable()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.MultiChannelSwitch(22));
        var hub = ZWaveTestHost.CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForSwitchAsync(hub, 22, 2);
        var device = hub.Devices[22];
        simulator.Nodes[22].On<ManufacturerSpecificGet>(_ => null);

        // Act
        var operation = device.SendAsync(2, async (endpoint, token) =>
        {
            // The operation holds the endpoint when the reinterview discards the node's endpoints.
            await device.ReinterviewAsync(token);
            await AsyncTestHelpers.WaitUntilAsync(() => !endpoint.Node.Endpoints.Contains(endpoint));
            await endpoint.SwitchBinary.SetAsync(true, token);
        }, readBack: null, CancellationToken.None);

        // Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => operation.WaitAsync(TestTimeouts.Default));
        Assert.Contains("Endpoint 2 of node 22 is not available: a reinterview set it aside", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(simulator.Nodes[22].Received, item => item is { Endpoint: 2, Command: SwitchBinarySet });
    }

    [Fact]
    public async Task WhenARequestToADeadNodeFails_ThenTheErrorSaysTheNodeIsPresumedDead()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.Dead(25));
        var hub = ZWaveTestHost.CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        var device = await WaitForDeadDeviceAsync(hub, 25);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => device.SetConfigurationParameterAsync(1, 5, 1, CancellationToken.None).WaitAsync(TestTimeouts.Default));
        Assert.Contains("presumed dead", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenANameChanges_ThenItAppliesAtOnceAndAChangedOptionReconnects()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var hub = ZWaveTestHost.CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForSwitchAsync(hub, 20, 0);

        // Act
        hub.DeviceConfigurations = new() { [20] = new ZWaveDeviceConfiguration { Name = "Plug" } };
        await hub.ApplyConfigurationAsync(CancellationToken.None);
        var titleAfterRename = hub.Devices[20].Title;
        await hub.Devices[20].PingAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        var connectsAfterRename = simulator.CountConnects();
        hub.ConfigureLifeline = false;
        await hub.ApplyConfigurationAsync(CancellationToken.None);

        // Assert
        Assert.Equal("Plug", titleAfterRename);
        Assert.Equal(1, connectsAfterRename);
        await AsyncTestHelpers.WaitUntilAsync(() => simulator.CountConnects() == 2 && hub.IsConnected);
    }

    [Fact]
    public async Task WhenADeviceIsInterviewedAgain_ThenItCompletesAndKeepsItsComponents()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var hub = ZWaveTestHost.CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        var component = await WaitForSwitchAsync(hub, 20, 0);
        var identityReads = CountIdentityReads(simulator, 20);

        // Act
        await hub.Devices[20].ReinterviewAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() =>
            CountIdentityReads(simulator, 20) > identityReads && hub.Devices[20].InterviewOutcome == ZWaveInterviewOutcome.Complete);
        Assert.Same(component, hub.Devices[20].Switches[0]);
        Assert.Equal("ZW090 (20)", hub.Devices[20].Title);
    }

    [Fact]
    public async Task WhenADeviceIsInterviewedAgainAsSoonAsTheHubIsConnected_ThenTheInterviewIsAccepted()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var host = ZWaveTestHost.Create(simulator);
        var hub = host.Hub!;
        var reinterview = new TaskCompletionSource<Task>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var reinterviewOnConnect = ((IInterceptorSubject)host).Context.GetPropertyChangeObservable(ImmediateScheduler.Instance).Subscribe(change =>
        {
            // Runs on the background service as it reports the connection, the earliest an operation can run.
            if (ReferenceEquals(change.Property.Subject, hub) && change.Property.Name == nameof(ZWaveHub.IsConnected) && hub.IsConnected)
            {
                reinterview.TrySetResult(hub.Devices[20].ReinterviewAsync(CancellationToken.None));
            }
        });

        // Act
        await using var running = await ZWaveTestHost.StartAsync(hub);
        var interview = await reinterview.Task.WaitAsync(TestTimeouts.Default);

        // Assert
        await interview.WaitAsync(TestTimeouts.Default);
        await WaitForSwitchAsync(hub, 20, 0);
    }

    [Fact]
    public async Task WhenADeadDeviceIsInterviewedAgain_ThenTheOperationReturnsWithoutWaitingForTheInterview()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.Dead(25));
        var hub = ZWaveTestHost.CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        var device = await WaitForDeadDeviceAsync(hub, 25);

        // Act
        await device.ReinterviewAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.NotEqual(ZWaveInterviewOutcome.Complete, device.InterviewOutcome);
    }

    [Fact]
    public async Task WhenTheInterviewStageIsLoweredByAReinterview_ThenNoComponentIsRemoved()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.MultiChannelSwitch(22));
        var hub = ZWaveTestHost.CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        var first = await WaitForSwitchAsync(hub, 22, 1);
        var second = await WaitForSwitchAsync(hub, 22, 2);
        var device = hub.Devices[22];

        // The node no longer answers its identity, so the interview stays before Complete.
        simulator.Nodes[22].On<ManufacturerSpecificGet>(_ => null);

        // Act
        await device.ReinterviewAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => device.InterviewOutcome == ZWaveInterviewOutcome.InProgress && device.InterviewStage != ZWaveInterviewStage.Complete);

        // Assert
        Assert.Same(first, device.Switches[1]);
        Assert.Same(second, device.Switches[2]);
        Assert.Equal(2, device.Switches.Count);
    }

    [Fact]
    public async Task WhenADeviceIsRefreshed_ThenItsValuesAreReadAgain()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var hub = ZWaveTestHost.CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        var component = await WaitForSwitchAsync(hub, 20, 0);
        simulator.Nodes[20].On<SwitchBinaryGet>(_ => new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.On });

        // Act
        await hub.Devices[20].RefreshAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => component.IsOn == true);
    }

    [Fact]
    public async Task WhenTheInterviewHasNotCompleted_ThenRefreshIsDisabledAndFailsUntilItCompletes()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(30));
        var hub = ZWaveTestHost.CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await AsyncTestHelpers.WaitUntilAsync(() => hub.IsConnected && hub.Devices.ContainsKey(30));
        var device = hub.Devices[30];

        // Act
        var isEnabledBeforeTheInterview = device.Refresh_IsEnabled;
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => device.RefreshAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default));
        simulator.WakeUp(30);
        await AsyncTestHelpers.WaitUntilAsync(() => device.InterviewOutcome == ZWaveInterviewOutcome.Complete);

        // Assert
        Assert.False(isEnabledBeforeTheInterview);
        Assert.Equal("The interview of node 30 has not completed, so the values to read are not known yet.", exception.Message);
        Assert.True(device.Refresh_IsEnabled);
    }

    [Fact]
    public async Task WhenADeviceIsPinged_ThenANoOperationFrameIsSentAndItsAcknowledgementIsReturned()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var hub = ZWaveTestHost.CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForSwitchAsync(hub, 20, 0);
        var pingsBefore = CountPings(simulator, 20);

        // Act
        var isAcknowledged = await hub.Devices[20].PingAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.True(isAcknowledged);
        Assert.Equal(pingsBefore + 1, CountPings(simulator, 20));
    }

    [Fact]
    public async Task WhenTheStickIsDisconnected_ThenAnOperationFailsAsNotConnected()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var hub = ZWaveTestHost.CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        var component = await WaitForSwitchAsync(hub, 20, 0);

        // Act
        simulator.Stick.Disconnect();
        await AsyncTestHelpers.WaitUntilAsync(() => !hub.IsConnected && hub.Status == ServiceStatus.Error);

        // Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() => component.TurnOnAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default));
        Assert.NotNull(hub.StatusMessage);
        Assert.False(hub.Devices[20].IsConnected);
    }

    [Fact]
    public async Task WhenASleepingDeviceIsNotCompleteAfterAReconnect_ThenItKeepsItsTitleComponentsAndValues()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(30));
        var hub = ZWaveTestHost.CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await AsyncTestHelpers.WaitUntilAsync(() => hub.IsConnected && hub.Devices.ContainsKey(30));
        simulator.WakeUp(30);
        await AsyncTestHelpers.WaitUntilAsync(() =>
            hub.Devices[30].TemperatureSensors.TryGetValue(0, out var sensor) && sensor.Temperature == 21.5m &&
            hub.Devices[30].Battery?.BatteryLevel == 0.87m);
        var device = hub.Devices[30];
        var sensor = device.TemperatureSensors[0];
        var title = device.Title;

        // Act
        simulator.Stick.Disconnect();
        await AsyncTestHelpers.WaitUntilAsync(() => !hub.IsConnected);
        await simulator.Time.WaitForTimerAsync(ZWaveHub.InitialReconnectDelay);
        simulator.Time.Advance(ZWaveHub.InitialReconnectDelay);
        await AsyncTestHelpers.WaitUntilAsync(() => hub.IsConnected);

        // Assert
        Assert.NotEqual(ZWaveInterviewOutcome.Complete, device.InterviewOutcome);
        Assert.Same(device, hub.Devices[30]);
        Assert.Same(sensor, device.TemperatureSensors[0]);
        Assert.Equal(title, device.Title);
        Assert.Equal(21.5m, sensor.Temperature);
        Assert.Equal(0.87m, device.Battery?.BatteryLevel);
    }

    [Fact]
    public async Task WhenTheConfigurationChangesDuringTheBackoff_ThenTheHubConnectsAtOnce()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var hub = ZWaveTestHost.CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForSwitchAsync(hub, 20, 0);
        simulator.Stick.Disconnect();
        await simulator.Time.WaitForTimerAsync(ZWaveHub.InitialReconnectDelay);

        // Act
        hub.ConfigureLifeline = false;
        await hub.ApplyConfigurationAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => hub.IsConnected && hub.Devices[20].InterviewOutcome == ZWaveInterviewOutcome.Complete);
        Assert.Equal(2, simulator.CountConnects());
        Assert.Equal(TimeSpan.Zero, simulator.Time.Elapsed);
    }

    [Fact]
    public async Task WhenTheHubStopsDuringTheBackoff_ThenItStopsAtOnce()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var hub = ZWaveTestHost.CreateHub(simulator);
        var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForSwitchAsync(hub, 20, 0);
        simulator.Stick.Disconnect();
        await simulator.Time.WaitForTimerAsync(ZWaveHub.InitialReconnectDelay);

        // Act
        await running.DisposeAsync();

        // Assert
        Assert.Equal(ServiceStatus.Stopped, hub.Status);
        Assert.Null(hub.StatusMessage);
        Assert.False(hub.IsConnected);
        Assert.False(simulator.Stick.HasOpenStream);
        Assert.Equal(1, simulator.CountConnects());
    }

    [Fact]
    public async Task WhenTheHubStopsWhileItOpensTheConnection_ThenItStopsAtOnce()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var transport = new PendingTransport();
        var hub = ZWaveTestHost.CreateHub(simulator, configure: hub => hub.TransportFactory = _ => transport);
        var running = await ZWaveTestHost.StartAsync(hub);
        await transport.OpenStarted.Task.WaitAsync(TestTimeouts.Default);

        // Act
        await running.DisposeAsync();

        // Assert
        Assert.Equal(ServiceStatus.Stopped, hub.Status);
        Assert.Null(hub.StatusMessage);
        Assert.False(hub.IsConnected);
    }

    [Fact]
    public async Task WhenConnectsFailInARow_ThenTheBackoffDoublesAndASuccessfulConnectResetsIt()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var failingTransport = new FailingTransport();
        IZWaveTransport transport = failingTransport;
        var hub = ZWaveTestHost.CreateHub(simulator, configure: hub => hub.TransportFactory = _ => transport);
        await using var running = await ZWaveTestHost.StartAsync(hub);

        // Act
        await simulator.Time.WaitForTimerAsync(ZWaveHub.GetReconnectDelay(1));
        simulator.Time.Advance(ZWaveHub.GetReconnectDelay(1));
        await simulator.Time.WaitForTimerAsync(ZWaveHub.GetReconnectDelay(2));
        transport = simulator;
        simulator.Time.Advance(ZWaveHub.GetReconnectDelay(2));
        await WaitForSwitchAsync(hub, 20, 0);
        simulator.Stick.Disconnect();

        // Assert
        await simulator.Time.WaitForTimerAsync(ZWaveHub.InitialReconnectDelay, occurrence: 2);
        Assert.Equal(2, failingTransport.OpenCount);
    }

    [Fact]
    public async Task WhenANodeLeftTheNetworkAtAReconnect_ThenItsDeviceIsRemovedAndTheOthersAreKept()
    {
        // Arrange
        var first = new SimulatedController(SimulatedNodes.BinarySwitch(20), SimulatedNodes.BinarySwitch(21));
        var second = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        IZWaveTransport transport = first;
        var hub = ZWaveTestHost.CreateHub(first, configure: hub => hub.TransportFactory = _ => transport);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        var component = await WaitForSwitchAsync(hub, 20, 0);
        await WaitForSwitchAsync(hub, 21, 0);
        var device = hub.Devices[20];

        // Act
        transport = second;
        first.Stick.Disconnect();
        await first.Time.WaitForTimerAsync(ZWaveHub.InitialReconnectDelay);
        first.Time.Advance(ZWaveHub.InitialReconnectDelay);
        await AsyncTestHelpers.WaitUntilAsync(() => hub.IsConnected && !hub.Devices.ContainsKey(21));

        // Assert
        Assert.Same(device, hub.Devices[20]);
        Assert.Same(component, device.Switches[0]);
        Assert.Equal(new[] { 20 }, hub.NetworkNodeIds);
    }

    [Fact]
    public async Task WhenTheStickBelongsToAnotherNetworkAtAReconnect_ThenEveryDeviceIsNewAndTheOldOnesAreDisposed()
    {
        // Arrange
        var first = new SimulatedController(TestNodes.SceneSwitch(20));
        var second = new SimulatedController(TestNodes.SceneSwitch(20));
        second.Stick.SetResponse(FunctionId.GetControllerId, 0x0B, 0xAD, 0xF0, 0x0D, SimulatedController.OwnNodeId);
        IZWaveTransport transport = first;
        var hub = ZWaveTestHost.CreateHub(first, configure: hub => hub.TransportFactory = _ => transport);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        var component = await WaitForSwitchAsync(hub, 20, 0);
        var device = hub.Devices[20];
        var isOldDeviceDisposed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var buttonSubscription = device.Buttons[1].Subscribe(_ => { }, isOldDeviceDisposed.SetResult);

        // Act
        transport = second;
        first.Stick.Disconnect();
        await first.Time.WaitForTimerAsync(ZWaveHub.InitialReconnectDelay);
        first.Time.Advance(ZWaveHub.InitialReconnectDelay);
        await AsyncTestHelpers.WaitUntilAsync(() =>
            hub.Devices.TryGetValue(20, out var current) &&
            !ReferenceEquals(current, device) &&
            current.Switches.TryGetValue(0, out var currentSwitch) &&
            currentSwitch.IsOn is not null);

        // Assert
        await isOldDeviceDisposed.Task.WaitAsync(TestTimeouts.Default);
        Assert.NotSame(component, hub.Devices[20].Switches[0]);
        Assert.Equal("******0D", hub.MaskedHomeId);
    }

    [Fact]
    public async Task WhenTheStickBelongsToAnotherNetworkAtAReconnectWithHiddenDevices_ThenEveryDeviceIsNew()
    {
        // Arrange
        var first = new SimulatedController(SimulatedNodes.BinarySwitch(20), SimulatedNodes.BinarySwitch(21));
        var second = new SimulatedController(SimulatedNodes.BinarySwitch(20), SimulatedNodes.BinarySwitch(21));
        second.Stick.SetResponse(FunctionId.GetControllerId, 0x0B, 0xAD, 0xF0, 0x0D, SimulatedController.OwnNodeId);
        IZWaveTransport transport = first;
        var hub = ZWaveTestHost.CreateHub(first, configure: hub =>
        {
            hub.TransportFactory = _ => transport;
            hub.HomeId = SimulatedController.HomeId;
            hub.DeviceConfigurations = new() { [21] = new ZWaveDeviceConfiguration { IsHidden = true } };
        });
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForSwitchAsync(hub, 20, 0);
        var device = hub.Devices[20];

        // Act
        transport = second;
        first.Stick.Disconnect();
        await first.Time.WaitForTimerAsync(ZWaveHub.InitialReconnectDelay);
        first.Time.Advance(ZWaveHub.InitialReconnectDelay);
        await WaitForSwitchAsync(hub, 21, 0);

        // Assert
        Assert.True(hub.IsHomeIdMismatch);
        Assert.NotSame(device, hub.Devices[20]);
        Assert.Equal(2, second.CountConnects());
    }

    [Fact]
    public async Task WhenTheHubIsDisposedWithoutAStop_ThenTheConnectionIsClosed()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var hub = ZWaveTestHost.CreateHub(simulator);
        await hub.StartAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        await WaitForSwitchAsync(hub, 20, 0);

        // Act
        hub.Dispose();

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => hub.Status == ServiceStatus.Stopped && !simulator.Stick.HasOpenStream);
        Assert.False(hub.IsConnected);
    }

    [Fact]
    public async Task WhenTheHubIsDisposedWithoutAStopWhileItWritesTheAdoptedHomeId_ThenItStopsWithoutAnError()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var logger = new RecordingLogger<ZWaveHub>();
        var host = ZWaveTestHost.Create(simulator, logger: logger);
        var writeGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.WriteGate = writeGate;
        var hub = host.Hub!;
        await hub.StartAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        await host.WriteStarted.Task.WaitAsync(TestTimeouts.Default);

        // Act
        hub.Dispose();
        writeGate.SetResult();

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => hub.ExecuteTask?.IsCompleted == true);
        Assert.Equal(ServiceStatus.Stopped, hub.Status);
        Assert.False(simulator.Stick.HasOpenStream);
        Assert.Empty(logger.Warnings);
    }

    [Fact]
    public async Task WhenTheHubIsDisposedWithoutAStopWhileAHandlerRuns_ThenWhatTheHandlerCreatesIsDisposed()
    {
        // Arrange
        var simulator = new SimulatedController(TestNodes.BinarySensorVersion1WithButton(41));
        WriteHold? hold = null;
        var host = ZWaveTestHost.Create(simulator, configureContext: context =>
        {
            // Holds the handler of the tamper report at its first write, before it creates the tamper sensor.
            hold = new WriteHold(property => property.Subject is ZWaveDevice && property.Name == nameof(ZWaveDevice.LastUpdated));
            context.WithService(() => hold, _ => false);
        });
        var hub = host.Hub!;
        await hub.StartAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // The refresh of the current values follows the complete interview. Its idle report, the last one before the tamper
        // report, creates this entry, so the hold cannot take that report instead.
        var device = await WaitForAsync(hub, 41, device => device.Values.GetValueOrDefault("0-BinarySensor")?.LastUpdated is null ? null : device);

        // The device disposes its button after its tamper sensor, so the button's completion shows both are disposed.
        var isDeviceDisposed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var buttonSubscription = device.Buttons[1].Subscribe(_ => { }, isDeviceDisposed.SetResult);
        hold!.Arm();

        // A later time, so that the report changes the device's last update: an unchanged value is not written.
        simulator.Time.Advance(TimeSpan.FromMilliseconds(1));
        simulator.SendCommand(41, new SensorBinaryReport { SensorValue = SensorBinarySensorValue.DetectedAnEvent, SensorType = 8 });
        await hold.Entered.Task.WaitAsync(TestTimeouts.Default);

        // Act
        hub.Dispose();
        hold.Release.SetResult();
        await AsyncTestHelpers.WaitUntilAsync(() => hub.ExecuteTask?.IsCompleted == true);
        await isDeviceDisposed.Task.WaitAsync(TestTimeouts.Default);
        simulator.Time.Advance(ZWaveTamperSensor.ResetTimeout);

        // Assert
        Assert.True(device.Tamper?.IsTampered);
    }

    // The outcome follows the status, so both are waited for.
    private static Task<ZWaveDevice> WaitForDeadDeviceAsync(ZWaveHub hub, int nodeId) =>
        WaitForAsync(hub, nodeId, device => device is { Status: ZWaveNodeStatus.Dead, InterviewOutcome: ZWaveInterviewOutcome.WaitingForNode } ? device : null);

    private static int CountPings(SimulatedController simulator, byte nodeId) =>
        simulator.Stick.ReceivedDataFrames.Count(frame =>
            frame.Function == FunctionId.SendData && frame.Payload[0] == nodeId && frame.Payload[1] == 1 && frame.Payload[2] == (byte)ZWaveCommandClassId.NoOperation);

    // Each interview reads the node's identity once.
    private static int CountIdentityReads(SimulatedController simulator, byte nodeId) =>
        simulator.Nodes[nodeId].Received.Count(item => item.Command is ManufacturerSpecificGet);

    private sealed class PendingTransport : IZWaveTransport
    {
        public TaskCompletionSource OpenStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async ValueTask<Stream> OpenAsync(CancellationToken cancellationToken)
        {
            OpenStarted.TrySetResult();
            await new TaskCompletionSource().Task.WaitAsync(cancellationToken);
            throw new InvalidOperationException("Not reached: the open only ends by cancellation.");
        }
    }

    private sealed class FailingTransport : IZWaveTransport
    {
        private int _openCount;

        public int OpenCount => Volatile.Read(ref _openCount);

        public ValueTask<Stream> OpenAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _openCount);
            return ValueTask.FromException<Stream>(new IOException("The port does not exist."));
        }
    }
}
