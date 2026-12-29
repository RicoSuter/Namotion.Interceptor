using Microsoft.Extensions.Logging;
using Namotion.Devices.ZWave.Tests.Testing;
using Namotion.Interceptor;
using Namotion.Interceptor.Testing;
using Namotion.ZWave;
using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.SerialApi;
using Namotion.ZWave.Tests.Testing;
using Namotion.ZWave.Tests.Testing.Simulation;
using static Namotion.Devices.ZWave.Tests.Testing.ZWaveHubWaits;

namespace Namotion.Devices.ZWave.Tests;

/// <summary>The saved data of a node ID that means another device or none now: its name and hidden setting.</summary>
public class ZWaveHubSavedDataTests
{
    private const uint OtherHomeId = 0x12345678;

    [Fact]
    public async Task WhenAnIdWithSavedDataIsAssigned_ThenNothingOfItAppliesToTheNewDeviceAlsoWhileTheSaveHangs()
    {
        // Arrange: number 24 is hidden and named, and an observer applies each change of the configurations.
        var simulator = CreateSimulator();
        simulator.SetNetworkNodes(20);
        var observer = new WriteObserver(property => property.Subject is ZWaveHub && property.Name == nameof(ZWaveHub.DeviceConfigurations));
        var host = CreateHost(
            simulator,
            hub => hub.DeviceConfigurations = new()
            {
                [20] = new ZWaveDeviceConfiguration { Name = "Plug" },
                [24] = new ZWaveDeviceConfiguration { Name = "Old device", IsHidden = true }
            },
            observer: observer);
        var hub = host.Hub!;
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForReadyAsync(hub);
        observer.Written = () => _ = hub.ApplyConfigurationAsync(CancellationToken.None);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.WriteGate = gate;
        var version = hub.GetDeviceConfigurationVersion(24);

        // Act
        await hub.StartPairingAsync(null, CancellationToken.None).WaitAsync(TestTimeouts.Default);
        simulator.FinishAdd(24);
        await WaitForSwitchAsync(hub, 24, 0);
        await AsyncTestHelpers.WaitUntilAsync(() => hub.CurrentOperation == ZWaveHubOperationKind.None && hub.LastOperationResult is not null);
        var isReconnecting = hub.IsAttemptEnding;
        await hub.ApplyConfigurationAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        var isReconnectingAfterApply = hub.IsAttemptEnding;
        var title = hub.Devices[24].Title;
        var writeCount = host.WriteCount;
        gate.SetResult();

        // Assert
        Assert.False(isReconnecting || isReconnectingAfterApply);
        Assert.Equal("ZW090 (24)", title);
        Assert.Equal(1, writeCount);
        Assert.Equal("Device 24 was added without encryption (no S0/S2).", hub.LastOperationResult);
        Assert.Equal([20], hub.DeviceConfigurations.Keys);
        Assert.Equal(version + 1, hub.GetDeviceConfigurationVersion(24));
        Assert.Equal(0, hub.GetDeviceConfigurationVersion(20));
        Assert.Equal(1, simulator.CountConnects());
    }

    [Fact]
    public async Task WhenTheConfiguredHomeIdChangesDuringAnAdd_ThenNothingIsDeletedAndTheNodeIsNotPublished()
    {
        // Arrange
        var simulator = CreateSimulator();
        simulator.SetNetworkNodes(20);
        var host = CreateHost(simulator, hub => hub.DeviceConfigurations = new() { [24] = new ZWaveDeviceConfiguration { Name = "Old device" } });
        var hub = host.Hub!;
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForReadyAsync(hub);
        await hub.StartPairingAsync(null, CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Act
        hub.HomeId = OtherHomeId;
        simulator.FinishAdd(24);
        await AsyncTestHelpers.WaitUntilAsync(() => simulator.CountConnects() == 2 && hub is { IsConnected: true, CurrentOperation: ZWaveHubOperationKind.None } && hub.Devices.ContainsKey(24));

        // Assert
        Assert.StartsWith("The result is unclear", hub.LastOperationResult, StringComparison.Ordinal);
        Assert.Equal("Old device", hub.DeviceConfigurations[24].Name);
        Assert.Equal("ZW090 (20)", (await WaitForAsync(hub, 20, device => device.Model is null ? null : device)).Title);
        Assert.Equal(0, hub.GetDeviceConfigurationVersion(24));
        Assert.Equal(0, host.WriteCount);
    }

    [Theory]
    [InlineData(SimulatorHomeId.Same, true)]
    [InlineData(SimulatorHomeId.Missing, true)]
    [InlineData(SimulatorHomeId.Other, false)]
    public async Task WhenADeviceIsRemoved_ThenItsSavedDataIsDeletedWhileDisconnectedOnlyForTheSameNetwork(SimulatorHomeId homeId, bool isDeleted)
    {
        // Arrange
        var simulator = CreateSimulator();
        var host = CreateHost(simulator, hub => hub.DeviceConfigurations = new()
        {
            [20] = new ZWaveDeviceConfiguration { Name = "Plug" },
            [24] = new ZWaveDeviceConfiguration { Name = "Lamp" }
        });
        var hub = host.Hub!;
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForSwitchAsync(hub, 24, 0);
        await WaitForReadyAsync(hub);
        var kept = hub.Devices[20];
        var removed = hub.Devices[24];
        (bool IsConnected, bool HasDevice, int Connects)? stateAtTheWrite = null;
        host.WriteResult = () =>
        {
            stateAtTheWrite ??= (hub.Controller is not null, hub.Devices.ContainsKey(24), simulator.CountConnects());
            return true;
        };

        // Act
        await hub.StartRemovingDeviceAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        hub.HomeId = homeId switch
        {
            SimulatorHomeId.Same => SimulatedController.HomeId,
            SimulatorHomeId.Missing => null,
            _ => OtherHomeId
        };
        FinishRemoval(simulator, 24);
        await AsyncTestHelpers.WaitUntilAsync(() => simulator.CountConnects() >= 2 && hub.IsConnected && hub.CurrentOperation == ZWaveHubOperationKind.None);

        // Assert
        Assert.Equal("Device 24 was removed.", hub.LastOperationResult);
        Assert.Equal(isDeleted ? [20] : [20, 24], hub.DeviceConfigurations.Keys.Order());
        Assert.Equal(isDeleted ? 1 : 0, hub.GetDeviceConfigurationVersion(24));
        Assert.Equal([20], hub.Devices.Keys);
        Assert.Same(kept, hub.Devices[20]);
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => removed.PingAsync(CancellationToken.None));
        Assert.Equal("Device 24 is no longer part of the hub.", exception.Message);
        Assert.Equal(isDeleted ? (false, false, 1) : null, stateAtTheWrite);
    }

    [Fact]
    public async Task WhenANumberIsUsedAgainAfterARemoval_ThenLaterReconnectsKeepItsDeviceAndData()
    {
        // Arrange
        var simulator = CreateSimulator();
        var hub = CreateHost(simulator).Hub!;
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForReadyAsync(hub);
        await hub.StartRemovingDeviceAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        FinishRemoval(simulator, 24);
        await AsyncTestHelpers.WaitUntilAsync(() => simulator.CountConnects() == 2);
        await WaitForReadyAsync(hub);

        // Act: another program adds a device with the number, the user names it and the hub reconnects.
        simulator.AddNetworkNode(24);
        await hub.ReconnectAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => simulator.CountConnects() == 3 && hub.IsConnected && hub.Devices.ContainsKey(24));
        var device = hub.Devices[24];
        await device.UpdateConfigurationAsync("New lamp", isHidden: false, CancellationToken.None).WaitAsync(TestTimeouts.Default);
        await hub.ReconnectAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => simulator.CountConnects() == 4);
        await WaitForReadyAsync(hub);

        // Assert
        Assert.Equal("New lamp", hub.DeviceConfigurations[24].Name);
        Assert.Same(device, hub.Devices[24]);
    }

    [Fact]
    public async Task WhenTheHubStopsWhileTheSaveOfADeletionHangs_ThenItDoesNotWaitForIt()
    {
        // Arrange
        var simulator = CreateSimulator();
        var host = CreateHost(simulator);
        var hub = host.Hub!;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.WriteGate = gate;
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForReadyAsync(hub);
        await hub.StartRemovingDeviceAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        FinishRemoval(simulator, 24);
        await host.WriteStarted.Task.WaitAsync(TestTimeouts.Default);

        // Act & Assert
        try
        {
            await hub.StopAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        }
        finally
        {
            gate.SetResult();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenAnAssignedIdOfAnEndedOperationIsHandledLate_ThenNothingIsDeleted(bool isAnotherRunning)
    {
        // Arrange
        var simulator = CreateSimulator();
        var host = CreateHost(simulator, hub => hub.DeviceConfigurations = new() { [24] = new ZWaveDeviceConfiguration { Name = "New lamp" } });
        var hub = host.Hub!;
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForReadyAsync(hub);
        var ended = new ZWaveHubOperation(ZWaveHubOperationKind.AddingDevice, hub.Controller!);
        if (isAnotherRunning)
        {
            await hub.StartPairingAsync(null, CancellationToken.None).WaitAsync(TestTimeouts.Default);
        }

        // Act: the SDK calls it on the thread pool, which can run it after the operation ended.
        await Assert.ThrowsAsync<InvalidOperationException>(() => hub.Operations.OnNodeIdAssignedAsync(ended, 24));

        // Assert
        Assert.Equal("New lamp", hub.DeviceConfigurations[24].Name);
        Assert.Equal(0, hub.GetDeviceConfigurationVersion(24));
        Assert.Equal(0, host.WriteCount);
    }

    [Fact]
    public async Task WhenTheObserversThrowAsARemovedDeviceIsDeleted_ThenItsDataIsDeletedAndSavedAndTheHubReconnects()
    {
        // Arrange
        var simulator = CreateSimulator();
        var observer = new WriteObserver(property => property.Subject is ZWaveHub && property.Name is nameof(ZWaveHub.Devices) or nameof(ZWaveHub.DeviceConfigurations));
        var host = CreateHost(simulator, hub => hub.DeviceConfigurations = new() { [24] = new ZWaveDeviceConfiguration { Name = "Lamp" } }, observer: observer);
        var hub = host.Hub!;
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForSwitchAsync(hub, 24, 0);
        await WaitForReadyAsync(hub);
        await hub.StartRemovingDeviceAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        (bool HasDevice, bool HasConfiguration)? stateAtTheWrite = null;
        host.WriteResult = () =>
        {
            stateAtTheWrite = (hub.Devices.ContainsKey(24), hub.DeviceConfigurations.ContainsKey(24));
            return true;
        };
        observer.Written = () => throw new InvalidOperationException("The observer failed.");

        // Act
        FinishRemoval(simulator, 24);
        await AsyncTestHelpers.WaitUntilAsync(() => simulator.CountConnects() == 2);
        await WaitForReadyAsync(hub);

        // Assert
        Assert.Equal((false, false), stateAtTheWrite);
        Assert.Equal("Device 24 was removed.", hub.LastOperationResult);
        Assert.Equal(1, host.WriteCount);
    }

    [Fact]
    public async Task WhenAnObserverThrowsAsTheDataOfAnAssignedIdIsDeleted_ThenTheDeviceIsAddedAndTheDeletionIsSaved()
    {
        // Arrange
        var simulator = CreateSimulator();
        simulator.SetNetworkNodes(20);
        var observer = new WriteObserver(property => property.Subject is ZWaveHub && property.Name == nameof(ZWaveHub.DeviceConfigurations));
        var host = CreateHost(simulator, hub => hub.DeviceConfigurations = new() { [24] = new ZWaveDeviceConfiguration { Name = "Old device" } }, observer: observer);
        var hub = host.Hub!;
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForReadyAsync(hub);
        observer.Written = () => throw new InvalidOperationException("The observer failed.");

        // Act
        await hub.StartPairingAsync(null, CancellationToken.None).WaitAsync(TestTimeouts.Default);
        simulator.FinishAdd(24);
        await AsyncTestHelpers.WaitUntilAsync(() => hub.LastOperationResult is not null);

        // Assert
        Assert.Equal("Device 24 was added without encryption (no S0/S2).", hub.LastOperationResult);
        Assert.Empty(hub.DeviceConfigurations);
        await host.WriteStarted.Task.WaitAsync(TestTimeouts.Default);
    }

    [Fact]
    public async Task WhenAnIdInUseIsAssigned_ThenNothingChangesAndTheHubDoesNotReconnect()
    {
        // Arrange
        var simulator = CreateSimulator();
        var host = CreateHost(simulator, hub => hub.DeviceConfigurations = new() { [24] = new ZWaveDeviceConfiguration { Name = "Lamp" } });
        var hub = host.Hub!;
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForSwitchAsync(hub, 24, 0);
        await WaitForReadyAsync(hub);
        var device = hub.Devices[24];

        // Act
        await hub.StartPairingAsync(null, CancellationToken.None).WaitAsync(TestTimeouts.Default);
        simulator.FinishAdd(24);
        await AsyncTestHelpers.WaitUntilAsync(() => hub.LastOperationResult is not null && hub.CurrentOperation == ZWaveHubOperationKind.None);
        await hub.Devices[20].PingAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal("Device 24 is already in this network. Nothing was changed. If it doesn't work, use Interview Again.", hub.LastOperationResult);
        Assert.Same(device, hub.Devices[24]);
        Assert.Equal("Lamp", device.Title);
        Assert.Equal(0, hub.GetDeviceConfigurationVersion(24));
        Assert.Equal(0, host.WriteCount);
        Assert.Single(simulator.Nodes[24].Received, item => item.Command is ManufacturerSpecificGet);
        Assert.Equal(1, simulator.CountConnects());
        Assert.Null(hub.OperationBlockedReason);
    }

    [Fact]
    public async Task WhenTheNetworkWasChangedOutsideTheHub_ThenNothingStartsUntilAReconnect()
    {
        // Arrange: another program removed device 24, which the hub still shows.
        var simulator = CreateSimulator();
        var host = CreateHost(simulator);
        var hub = host.Hub!;
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForReadyAsync(hub);
        simulator.RemoveNetworkNode(24);

        // Act
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => hub.StartPairingAsync(null, CancellationToken.None).WaitAsync(TestTimeouts.Default));
        await hub.ReconnectAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => simulator.CountConnects() == 2 && !hub.Devices.ContainsKey(24));
        await WaitForReadyAsync(hub);
        await hub.StartPairingAsync(null, CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Contains("Reconnect first.", exception.Message, StringComparison.Ordinal);
        Assert.Null(hub.LastOperationResult);
        Assert.Equal(1, simulator.CountStarts(FunctionId.AddNodeToNetwork));
    }

    [Fact]
    public async Task WhenTheIdIsReusedWhileARequestOfTheRemovedDeviceStarts_ThenItDoesNotReachTheNewDevice()
    {
        // Arrange: the request goes on with the devices it read before, which contain its own.
        var simulator = CreateSimulator();
        var hold = new ReadHold(property => property.Subject is ZWaveHub && property.Name == nameof(ZWaveHub.Devices));
        var host = ZWaveTestHost.Create(simulator, configure: hub => hub.HomeId = SimulatedController.HomeId, configureContext: context => context.WithService(() => hold, _ => false));
        var hub = host.Hub!;
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForSwitchAsync(hub, 24, 0);
        await WaitForReadyAsync(hub);
        var old = hub.Devices[24];
        var request = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() =>
        {
            hold.Arm();
            return old.SetConfigurationParameterAsync(1, 5, 1, CancellationToken.None);
        });
        await hold.Entered.Task.WaitAsync(TestTimeouts.Default);

        // Act
        await hub.StartRemovingDeviceAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        FinishRemoval(simulator, 24);
        await AsyncTestHelpers.WaitUntilAsync(() => simulator.CountConnects() == 2 && !hub.Devices.ContainsKey(24));
        await WaitForReadyAsync(hub);
        simulator.SetNode(SimulatedNodes.BinarySwitch(24));
        await hub.StartPairingAsync(null, CancellationToken.None).WaitAsync(TestTimeouts.Default);
        simulator.FinishAdd(24);
        await AsyncTestHelpers.WaitUntilAsync(() => hub.Devices.ContainsKey(24));
        hold.Release.SetResult();

        // Assert
        await Assert.ThrowsAsync<ObjectDisposedException>(() => request.WaitAsync(TestTimeouts.Default));
        Assert.NotSame(old, hub.Devices[24]);
        Assert.DoesNotContain(simulator.Nodes[24].Received, item => item.Command is ConfigurationSet);
    }

    [Theory]
    [InlineData("returns false")]
    [InlineData("throws")]
    [InlineData("hangs")]
    [InlineData("no writer")]
    public async Task WhenTheDeletionAfterARemovalIsNotSaved_ThenTheHubGoesOnWithAWarningAndTheResultSaysSo(string failure)
    {
        // Arrange
        var simulator = CreateSimulator();
        var logger = new RecordingLogger<ZWaveHub>();
        var host = CreateHost(simulator, hub => hub.DeviceConfigurations = new() { [24] = new ZWaveDeviceConfiguration { Name = "Lamp" } }, logger);
        var hub = host.Hub!;
        if (failure == "no writer")
        {
            host.Hub = null;
        }

        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForReadyAsync(hub);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.WriteGate = failure == "hangs" ? gate : null;
        host.WriteResult = failure switch
        {
            "returns false" => () => false,
            "throws" => () => throw new IOException("The disk is full."),
            _ => null
        };

        // Act
        await hub.StartRemovingDeviceAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        FinishRemoval(simulator, 24);
        if (failure == "hangs")
        {
            await host.WriteStarted.Task.WaitAsync(TestTimeouts.Default);
            await AsyncTestHelpers.WaitUntilAsync(() =>
            {
                // Other waits can start a timer with the same time, so the time advances until this one ended.
                simulator.Time.Advance(ZWaveHub.ConfigurationSaveTimeout);
                return simulator.CountConnects() == 2;
            });
        }

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() =>
            simulator.CountConnects() == 2 && hub.IsConnected && hub.LastOperationResult == "Device 24 was removed. The deletion of the old name and hidden setting is not saved, see the log.");
        Assert.Empty(hub.DeviceConfigurations);
        Assert.Contains(logger.Warnings, message => message.Contains("the deleted name and hidden setting of node 24", StringComparison.Ordinal));
        gate.SetResult();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenTheDeletionForAnAddedDeviceIsNotSaved_ThenOnlyAFailureKnownBeforeTheEndIsInTheResult(bool isKnownBefore)
    {
        // Arrange
        var simulator = CreateSimulator();
        simulator.SetNetworkNodes(20);
        var logger = new RecordingLogger<ZWaveHub>();
        var host = CreateHost(simulator, hub => hub.DeviceConfigurations = new() { [24] = new ZWaveDeviceConfiguration { Name = "Old device" } }, logger);
        var hub = host.Hub!;
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForReadyAsync(hub);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.WriteGate = gate;
        host.WriteResult = () => false;

        // Act
        await hub.StartPairingAsync(null, CancellationToken.None).WaitAsync(TestTimeouts.Default);
        simulator.Management.SendProgress(SimulatedNetworkManagement.NodeFound);
        simulator.Management.SendNodeId(24);
        await host.WriteStarted.Task.WaitAsync(TestTimeouts.Default);
        if (isKnownBefore)
        {
            gate.SetResult();
            await WaitForWarningAsync();
        }

        simulator.AddNetworkNode(24);
        simulator.Management.SendProgress(SimulatedNetworkManagement.ProtocolDone);
        await AsyncTestHelpers.WaitUntilAsync(() => hub.LastOperationResult is not null && hub.CurrentOperation == ZWaveHubOperationKind.None);
        gate.TrySetResult();
        await WaitForWarningAsync();

        // Assert
        Assert.StartsWith("Device 24 was added", hub.LastOperationResult, StringComparison.Ordinal);
        Assert.Equal(isKnownBefore, hub.LastOperationResult!.EndsWith(" The deletion of the old name and hidden setting is not saved, see the log.", StringComparison.Ordinal));
        Assert.Empty(hub.DeviceConfigurations);

        Task WaitForWarningAsync() => AsyncTestHelpers.WaitUntilAsync(() =>
            logger.Warnings.Any(message => message.Contains("the deleted name and hidden setting of node 24", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task WhenRowsWereEditedBeforeANumberWasReused_ThenOnlyItsRowIsNotSaved()
    {
        // Arrange: what the hub dialog keeps from the first edit of each row on.
        var simulator = CreateSimulator();
        simulator.SetNetworkNodes(20);
        var host = CreateHost(simulator, hub => hub.DeviceConfigurations = new() { [24] = new ZWaveDeviceConfiguration { Name = "Old device" } });
        var hub = host.Hub!;
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForReadyAsync(hub);
        var changes = new Dictionary<int, ZWaveDeviceConfigurationChange>
        {
            [20] = new(new ZWaveDeviceConfiguration { Name = "Plug" }, hub.GetDeviceConfigurationVersion(20)),
            [24] = new(new ZWaveDeviceConfiguration { Name = "Old device", IsHidden = true }, hub.GetDeviceConfigurationVersion(24))
        };

        // Act
        await hub.StartPairingAsync(null, CancellationToken.None).WaitAsync(TestTimeouts.Default);
        simulator.FinishAdd(24);
        await AsyncTestHelpers.WaitUntilAsync(() => hub.Devices.ContainsKey(24) && hub.CurrentOperation == ZWaveHubOperationKind.None);
        var rejected = await hub.MergeDeviceConfigurationsAsync(changes, CancellationToken.None).WaitAsync(TestTimeouts.Default);
        var rejectedAgain = await hub.MergeDeviceConfigurationsAsync(
            new Dictionary<int, ZWaveDeviceConfigurationChange> { [24] = new(new ZWaveDeviceConfiguration { Name = "New device" }, hub.GetDeviceConfigurationVersion(24)) },
            CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal([24], rejected);
        Assert.Empty(rejectedAgain);
        Assert.Equal("Plug", hub.Devices[20].Title);
        Assert.Equal("New device", hub.Devices[24].Title);
        Assert.Equal(1, simulator.CountConnects());
    }

    [Fact]
    public async Task WhenADeviceIsRemovedAfterItsSaveFoundItInTheHub_ThenItsConfigurationIsNotSaved()
    {
        // Arrange: the save goes on after it found the device in the hub, its last read of them.
        var simulator = CreateSimulator();
        var hold = new ReadHold(property => property.Subject is ZWaveHub && property.Name == nameof(ZWaveHub.Devices));
        var host = ZWaveTestHost.Create(simulator, configure: hub => hub.HomeId = SimulatedController.HomeId, configureContext: context => context.WithService(() => hold, _ => false));
        var hub = host.Hub!;
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForReadyAsync(hub);
        var removed = hub.Devices[24];
        var save = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() =>
        {
            hold.Arm();
            return (Task)removed.UpdateConfigurationAsync("Old device", isHidden: true, CancellationToken.None);
        });
        await hold.Entered.Task.WaitAsync(TestTimeouts.Default);

        // Act: the deletion doesn't wait for the configuration lock, which the save holds.
        await hub.StartRemovingDeviceAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        FinishRemoval(simulator, 24);
        await AsyncTestHelpers.WaitUntilAsync(() => hub.GetDeviceConfigurationVersion(24) == 1);
        hold.Release.SetResult();
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => save.WaitAsync(TestTimeouts.Default));

        // Assert
        Assert.Equal("Device 24 is no longer part of the hub.", exception.Message);
        Assert.Empty(hub.DeviceConfigurations);
    }

    private static SimulatedController CreateSimulator() => new(SimulatedNodes.BinarySwitch(20), SimulatedNodes.BinarySwitch(24));

    // A hub of the simulator's network.
    private static ZWaveTestHost CreateHost(SimulatedController simulator, Action<ZWaveHub>? configure = null, ILogger<ZWaveHub>? logger = null, WriteObserver? observer = null) =>
        ZWaveTestHost.Create(
            simulator,
            logger: logger,
            configure: hub =>
            {
                hub.HomeId = SimulatedController.HomeId;
                configure?.Invoke(hub);
            },
            configureContext: context =>
            {
                if (observer is not null)
                {
                    context.WithService(() => observer, _ => false);
                }
            });

    private static void FinishRemoval(SimulatedController simulator, byte nodeId)
    {
        simulator.Management.SendProgress(SimulatedNetworkManagement.NodeFound);
        simulator.Management.SendNodeId(nodeId);
        simulator.RemoveNetworkNode(nodeId);
        simulator.Management.SendProgress(SimulatedNetworkManagement.Done);
    }

    /// <summary>The configured home ID when a removal ends.</summary>
    public enum SimulatorHomeId
    {
        Same,
        Missing,
        Other
    }
}
