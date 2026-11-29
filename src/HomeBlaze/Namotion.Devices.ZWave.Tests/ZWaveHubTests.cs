using System.Reactive.Concurrency;
using HomeBlaze.Abstractions;
using Namotion.Devices.ZWave.Tests.Testing;
using Namotion.Interceptor;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;
using Namotion.ZWave;
using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.Tests.Testing.Simulation;

namespace Namotion.Devices.ZWave.Tests;

public class ZWaveHubTests
{
    [Fact]
    public async Task WhenTheHubConnects_ThenEveryNodeButTheControllerGetsADeviceWithItsComponents()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var hub = ZWaveTestHost.CreateHub(simulator);

        // Act
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await AsyncTestHelpers.WaitUntilAsync(() => hub.Devices.TryGetValue(20, out var device) && device.Switches.TryGetValue(0, out var component) && component.IsOn == false);

        // Assert
        var device = hub.Devices[20];
        Assert.True(hub.IsConnected);
        Assert.Equal(ServiceStatus.Running, hub.Status);
        Assert.DoesNotContain(SimulatedController.OwnNodeId, hub.Devices.Keys);
        Assert.Equal(new[] { 20 }, hub.NetworkNodeIds);
        Assert.Equal("ZW090 (20)", device.Title);
        Assert.Equal("0086:0001:005A", device.ProductCode);
        Assert.Equal(ZWaveInterviewOutcome.Complete, device.InterviewOutcome);
        Assert.True(device.IsConnected);
        Assert.Equal("0086:0001:005A", hub.ProductCode);
        Assert.Equal("******01", hub.MaskedHomeId);
    }

    [Fact]
    public async Task WhenANodeSendsAReport_ThenTheComponentValueChanges()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var hub = ZWaveTestHost.CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await AsyncTestHelpers.WaitUntilAsync(() => hub.Devices.TryGetValue(20, out var device) && device.Switches.TryGetValue(0, out var component) && component.IsOn == false);

        // Act
        simulator.SendCommand(20, new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.On });

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => hub.Devices[20].Switches[0].IsOn == true);
    }

    [Fact]
    public async Task WhenNoConnectionIsConfigured_ThenTheHubReportsAnErrorAndOpensNothing()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var hub = ZWaveTestHost.CreateHub(simulator, configure: hub => hub.PortName = null);

        // Act
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await AsyncTestHelpers.WaitUntilAsync(() => hub.Status == ServiceStatus.Error);

        // Assert
        Assert.NotNull(hub.StatusMessage);
        Assert.False(hub.IsConnected);
        Assert.False(simulator.Stick.HasOpenStream);
    }

    [Fact]
    public async Task WhenNoHomeIdIsConfigured_ThenTheHubAdoptsTheHomeIdOfTheStick()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var host = ZWaveTestHost.Create(simulator);
        var hub = host.Hub!;

        // Act
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await AsyncTestHelpers.WaitUntilAsync(() => hub.IsConnected);

        // Assert
        Assert.Equal(SimulatedController.HomeId, hub.HomeId);
        Assert.False(hub.IsHomeIdMismatch);
        Assert.Equal(1, host.WriteCount);
    }

    [Fact]
    public async Task WhenTheConfigurationIsAppliedAsTheHubAdoptsTheHomeId_ThenTheHubDoesNotReconnect()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var host = ZWaveTestHost.Create(simulator);
        var hub = host.Hub!;
        using var applyOnAdoption = ((IInterceptorSubject)host).Context.GetPropertyChangeObservable(ImmediateScheduler.Instance).Subscribe(change =>
        {
            // A configuration writer that applies the configuration as soon as the home ID changes.
            if (ReferenceEquals(change.Property.Subject, hub) && change.Property.Name == nameof(ZWaveHub.HomeId))
            {
                hub.ApplyConfigurationAsync(CancellationToken.None).GetAwaiter().GetResult();
            }
        });

        // Act
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await AsyncTestHelpers.WaitUntilAsync(() => hub.Devices.TryGetValue(20, out var device) && device.InterviewOutcome == ZWaveInterviewOutcome.Complete);
        await hub.Devices[20].PingAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(SimulatedController.HomeId, hub.HomeId);
        Assert.Equal(1, simulator.CountConnects());
    }

    [Fact]
    public async Task WhenTheHubStops_ThenItIsStoppedAndDisconnected()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var hub = ZWaveTestHost.CreateHub(simulator);
        var running = await ZWaveTestHost.StartAsync(hub);
        await AsyncTestHelpers.WaitUntilAsync(() => hub.IsConnected);

        // Act
        await running.DisposeAsync();

        // Assert
        Assert.Equal(ServiceStatus.Stopped, hub.Status);
        Assert.False(hub.IsConnected);
        Assert.False(hub.Devices[20].IsConnected);
        Assert.False(simulator.Stick.HasOpenStream);
    }

    [Theory]
    [InlineData(null, 0)]
    [InlineData(ZWaveInterviewOutcome.NotStarted, 0)]
    [InlineData(ZWaveInterviewOutcome.InProgress, 1)]
    [InlineData(ZWaveInterviewOutcome.WaitingForNode, 1)]
    [InlineData(ZWaveInterviewOutcome.Complete, 0)]
    [InlineData(ZWaveInterviewOutcome.GivenUp, 0)]
    public void WhenADeviceHasAnInterviewOutcome_ThenOnlyAQueuedRunningOrWaitingInterviewCountsAsInProgress(ZWaveInterviewOutcome? outcome, int expectedCount)
    {
        // Arrange
        var hub = TestDevices.CreateHub();
        var device = new ZWaveDevice(hub, 20) { InterviewOutcome = outcome };

        // Act
        hub.Devices = new() { [20] = device };

        // Assert
        Assert.Equal(expectedCount, hub.InterviewInProgressCount);
    }

    [Fact]
    public async Task WhenTheHubIsStartedAfterItsDisposal_ThenItThrowsAndOpensNothing()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var hub = ZWaveTestHost.CreateHub(simulator);
        hub.Dispose();

        // Act & Assert
        await Assert.ThrowsAsync<ObjectDisposedException>(() => hub.StartAsync(CancellationToken.None));
        Assert.Null(hub.ExecuteTask);
        Assert.Equal(0, simulator.CountConnects());
    }

    [Fact]
    public async Task WhenADeviceConfigurationIsUpdated_ThenItIsWrittenAndTheNameAppliesWithoutAReconnect()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var host = ZWaveTestHost.Create(simulator, configure: hub => hub.HomeId = SimulatedController.HomeId);
        var hub = host.Hub!;
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await AsyncTestHelpers.WaitUntilAsync(() => hub.Devices.TryGetValue(20, out var device) && device.InterviewOutcome == ZWaveInterviewOutcome.Complete);
        var device = hub.Devices[20];

        // Act
        var isWritten = await device.UpdateConfigurationAsync(" Plug ", isHidden: false, CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.True(isWritten);
        Assert.Equal(1, host.WriteCount);
        Assert.Equal("Plug", device.Title);
        Assert.Equal("Plug", hub.DeviceConfigurations[20].Name);
        await device.PingAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        Assert.Equal(1, simulator.CountConnects());
        Assert.Same(device, hub.Devices[20]);
    }

    [Fact]
    public async Task WhenADeviceIsHiddenThroughItsConfiguration_ThenTheHubReconnectsAndRemovesIt()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20), SimulatedNodes.BinarySwitch(21));
        var hub = ZWaveTestHost.CreateHub(simulator, configure: hub => hub.HomeId = SimulatedController.HomeId);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await AsyncTestHelpers.WaitUntilAsync(() => hub.Devices.TryGetValue(21, out var device) && device.InterviewOutcome == ZWaveInterviewOutcome.Complete);
        var device = hub.Devices[21];

        // Act
        await device.UpdateConfigurationAsync(null, isHidden: true, CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => hub.IsConnected && !hub.Devices.ContainsKey(21));
        Assert.True(hub.Devices.ContainsKey(20));
        Assert.Equal(new[] { 20, 21 }, hub.NetworkNodeIds);
        Assert.True(hub.DeviceConfigurations[21].IsHidden);
    }

    [Fact]
    public async Task WhenDeviceConfigurationChangesAreMergedWhileADeviceSavesItsOwn_ThenBothAreKept()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var host = ZWaveTestHost.Create(simulator, configure: hub => hub.DeviceConfigurations = new()
        {
            [20] = new ZWaveDeviceConfiguration { Name = "Plug" },
            [21] = new ZWaveDeviceConfiguration { Name = "Lamp" },
            [22] = new ZWaveDeviceConfiguration { IsHidden = true }
        });
        var hub = host.Hub!;
        var writeGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.WriteGate = writeGate;
        var deviceSave = hub.UpdateDeviceConfigurationAsync(23, new ZWaveDeviceConfiguration { Name = "Sensor" }, CancellationToken.None);
        await host.WriteStarted.Task.WaitAsync(TestTimeouts.Default);

        // Act
        var merge = hub.MergeDeviceConfigurationsAsync(new Dictionary<int, ZWaveDeviceConfiguration?>
        {
            [20] = new ZWaveDeviceConfiguration { Name = "Kitchen plug" },
            [21] = null,
            [22] = new ZWaveDeviceConfiguration()
        }, CancellationToken.None);
        var isMergeDoneDuringTheDeviceSave = merge.IsCompleted;
        writeGate.SetResult();
        await deviceSave.WaitAsync(TestTimeouts.Default);
        await merge.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.False(isMergeDoneDuringTheDeviceSave);
        Assert.Equal(
            new Dictionary<int, ZWaveDeviceConfiguration>
            {
                [20] = new() { Name = "Kitchen plug" },
                [23] = new() { Name = "Sensor" }
            },
            hub.DeviceConfigurations);
        Assert.Equal(1, host.WriteCount);
    }

    [Fact]
    public async Task WhenAConnectionErrorIsFixed_ThenTheHubConnectsAtOnce()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var hub = ZWaveTestHost.CreateHub(simulator, configure: hub => hub.PortName = null);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await AsyncTestHelpers.WaitUntilAsync(() => hub.Status == ServiceStatus.Error);

        // Act
        hub.PortName = "/dev/serial/by-id/simulated";
        await hub.ApplyConfigurationAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => hub.IsConnected && hub.Status == ServiceStatus.Running);
        Assert.Null(hub.StatusMessage);
    }
}
