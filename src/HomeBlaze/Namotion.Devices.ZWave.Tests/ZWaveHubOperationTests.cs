using System.ComponentModel;
using System.Reflection;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Devices;
using Microsoft.Extensions.Logging;
using Namotion.Devices.ZWave.Tests.Testing;
using Namotion.Interceptor;
using Namotion.Interceptor.Testing;
using Namotion.ZWave;
using Namotion.ZWave.Network;
using Namotion.ZWave.SerialApi;
using Namotion.ZWave.Tests.Testing;
using Namotion.ZWave.Tests.Testing.Simulation;
using static Namotion.Devices.ZWave.Tests.Testing.ZWaveHubWaits;

namespace Namotion.Devices.ZWave.Tests;

/// <summary>Adding and removing devices through the hub: the contract, the state, and what waits for an operation.</summary>
public class ZWaveHubOperationTests
{
    private const byte AddFunction = FunctionId.AddNodeToNetwork;
    private const byte RemoveFunction = FunctionId.RemoveNodeFromNetwork;

    private static readonly HashSet<string> StateProperties =
    [
        nameof(ZWaveHub.IsConnected), nameof(ZWaveHub.Status), nameof(ZWaveHub.StatusMessage), nameof(ZWaveHub.OperationController),
        nameof(ZWaveHub.NetworkManagementState), nameof(ZWaveHub.IsReconnectPending), nameof(ZWaveHub.IsPairing),
        nameof(ZWaveHub.CurrentOperation), nameof(ZWaveHub.OperationStep), nameof(ZWaveHub.OperationDeadline),
        nameof(ZWaveHub.LastOperationResult), nameof(ZWaveHub.LastOperationTime), nameof(ZWaveHub.OperationBlockedReason),
        nameof(ZWaveHub.Devices), nameof(ZWaveHub.NetworkNodeIds)
    ];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenADeviceIsAdded_ThenItCanBeUsedOnceItIsInDevicesAndTheHubDoesNotReconnect(bool throwsInObservers)
    {
        // Arrange
        var simulator = CreateSimulator();
        var observer = new WriteObserver(IsState);
        var hub = CreateHub(simulator, observer);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForReadyAsync(hub);
        var existing = hub.Devices[20];
        var isPairingBefore = hub.IsPairing;
        observer.Written = throwsInObservers ? () => throw new InvalidOperationException("The observer failed.") : null;

        // Act
        await hub.StartPairingAsync(null, CancellationToken.None).WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => hub.IsPairing == true);
        var deadline = hub.OperationDeadline;
        simulator.Management.SendProgress(SimulatedNetworkManagement.NodeFound);
        await AsyncTestHelpers.WaitUntilAsync(() => hub.OperationStep == ZWaveNetworkOperationStep.DeviceFound && hub.IsPairing == false);
        simulator.Management.SendNodeId(24);
        simulator.AddNetworkNode(24);
        simulator.Management.SendProgress(SimulatedNetworkManagement.ProtocolDone);
        await AsyncTestHelpers.WaitUntilAsync(() => hub.Devices.ContainsKey(24));
        var isAcknowledged = await hub.Devices[24].PingAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => hub.CurrentOperation == ZWaveHubOperationKind.None);
        await WaitForSwitchAsync(hub, 24, 0);

        // Assert
        Assert.False(isPairingBefore);
        Assert.Equal(simulator.Time.GetUtcNow() + TimeSpan.FromMinutes(2), deadline);
        Assert.True(isAcknowledged);
        Assert.Equal("Device 24 was added without encryption (no S0/S2).", hub.LastOperationResult);
        Assert.Equal(simulator.Time.GetUtcNow(), hub.LastOperationTime);
        Assert.Null(hub.OperationStep);
        Assert.Null(hub.OperationDeadline);
        Assert.False(hub.IsPairing);
        Assert.Same(existing, hub.Devices[20]);
        Assert.Equal([20, 24], hub.NetworkNodeIds);
        Assert.Equal(1, simulator.CountConnects());
    }

    [Theory]
    [InlineData(90, 90)]
    [InlineData(600, 300)]
    public async Task WhenPairingStartsWithADuration_ThenItIsClampedToFiveMinutesAndACallWhileItWaitsRestartsIt(int seconds, int expectedSeconds)
    {
        // Arrange
        var simulator = CreateSimulator();
        var hub = CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForReadyAsync(hub);
        IPairingController pairing = hub;

        // Act
        await pairing.StartPairingAsync(TimeSpan.FromSeconds(60), CancellationToken.None).WaitAsync(TestTimeouts.Default);
        simulator.Time.Advance(TimeSpan.FromSeconds(30));
        await pairing.StartPairingAsync(TimeSpan.FromSeconds(seconds), CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() =>
            hub.CurrentOperation == ZWaveHubOperationKind.AddingDevice && hub.OperationDeadline == simulator.Time.GetUtcNow() + TimeSpan.FromSeconds(expectedSeconds));
        Assert.Equal(1, simulator.CountStarts(AddFunction));
        Assert.True(hub.StartPairing_IsEnabled);
        Assert.True(hub.StopPairing_IsEnabled);
        Assert.False(hub.StartRemovingDevice_IsEnabled);
        Assert.False(hub.StopRemovingDevice_IsEnabled);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task WhenTheDurationIsNotPositive_ThenStartingThrowsAlsoWhenItCannotStart(int seconds)
    {
        // Arrange
        var hub = TestDevices.CreateHub();

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => hub.StartPairingAsync(TimeSpan.FromSeconds(seconds), CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => hub.StartPairingAsync(null, CancellationToken.None));
        await hub.StopPairingAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        await hub.StopRemovingDeviceAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
    }

    [Fact]
    public async Task WhenPairingIsStartedAgainBeforeTheStickIsReady_ThenItWaitsForTheSameStartAndThenRestartsTheTime()
    {
        // Arrange
        var simulator = CreateSimulator();
        simulator.Management.ReportsReady = false;
        var hub = CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForReadyAsync(hub);

        // Act
        var first = hub.StartPairingAsync(TimeSpan.FromSeconds(60), CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => simulator.CountStarts(AddFunction) == 1);
        var second = hub.StartPairingAsync(TimeSpan.FromSeconds(200), CancellationToken.None);
        var isSecondDoneBefore = second.IsCompleted;
        var isPairingBefore = hub.IsPairing;
        simulator.Management.SendProgress(SimulatedNetworkManagement.LearnReady);
        await first.WaitAsync(TestTimeouts.Default);
        await second.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.False(isSecondDoneBefore);
        Assert.False(isPairingBefore);
        await AsyncTestHelpers.WaitUntilAsync(() => hub.OperationDeadline == simulator.Time.GetUtcNow() + TimeSpan.FromSeconds(200));
        Assert.Equal(1, simulator.CountStarts(AddFunction));
    }

    [Fact]
    public async Task WhenPairingIsStartedOrStoppedAfterADeviceWasFound_ThenStartingThrowsAndStoppingReturnsAtOnce()
    {
        // Arrange
        var simulator = CreateSimulator();
        var hub = CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForReadyAsync(hub);
        await hub.StartPairingAsync(null, CancellationToken.None).WaitAsync(TestTimeouts.Default);
        simulator.Management.SendProgress(SimulatedNetworkManagement.NodeFound);
        await AsyncTestHelpers.WaitUntilAsync(() => hub.OperationStep == ZWaveNetworkOperationStep.DeviceFound);

        // Act
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => hub.StartPairingAsync(null, CancellationToken.None).WaitAsync(TestTimeouts.Default));
        await hub.StopPairingAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal("The time can no longer be restarted, as a device was found or pairing ends.", exception.Message);
        Assert.Equal(ZWaveNetworkOperationStep.DeviceFound, hub.OperationStep);
        Assert.False(hub.StartPairing_IsEnabled);
        Assert.Empty(simulator.GetStops(AddFunction));
        Assert.Equal(TimeSpan.Zero, simulator.Time.Elapsed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenTheOperationIsStoppedBeforeTheStickIsReady_ThenItsStartFailsAndTheStickIsStopped(bool isRemoving)
    {
        // Arrange
        var simulator = CreateSimulator();
        simulator.Management.ReportsReady = false;
        var hub = CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForReadyAsync(hub);
        var function = isRemoving ? RemoveFunction : AddFunction;
        var start = isRemoving ? hub.StartRemovingDeviceAsync(CancellationToken.None) : hub.StartPairingAsync(null, CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => simulator.CountStarts(function) == 1);

        // Act
        await (isRemoving ? hub.StopRemovingDeviceAsync(CancellationToken.None) : hub.StopPairingAsync(CancellationToken.None)).WaitAsync(TestTimeouts.Default);
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => start.WaitAsync(TestTimeouts.Default));

        // Assert: stopping returned once the operation ended, and removing then reconnects.
        Assert.Equal("It was stopped before the stick was ready.", exception.Message);
        Assert.Equal(SimulatedControllerMode.Idle, simulator.Management.Mode);
        await AsyncTestHelpers.WaitUntilAsync(() => simulator.CountConnects() == (isRemoving ? 2 : 1) && hub.LastOperationResult == "No device was found.");
        await WaitForReadyAsync(hub);
    }

    [Fact]
    public async Task WhenPairingIsStoppedWhileTheStickWaits_ThenItReturnsOnceTheOperationEnded()
    {
        // Arrange
        var simulator = CreateSimulator();
        var hub = CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForReadyAsync(hub);
        await hub.StartPairingAsync(null, CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Act
        await hub.StopRemovingDeviceAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        var stopsOfTheOtherKind = simulator.GetStops(AddFunction);
        await hub.StopPairingAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Empty(stopsOfTheOtherKind);
        Assert.Equal(SimulatedControllerMode.Idle, simulator.Management.Mode);
        await AsyncTestHelpers.WaitUntilAsync(() => hub.IsPairing == false && hub.CurrentOperation == ZWaveHubOperationKind.None);
        Assert.Equal("No device was found.", hub.LastOperationResult);
        Assert.Equal(1, simulator.CountConnects());
    }

    [Fact]
    public async Task WhenStoppingTakesTooLong_ThenItReturnsAfterTenSecondsAndTheCleanupContinues()
    {
        // Arrange: no answer to the STOP. The response timeout has the same time as the limit, so the timers are counted.
        var simulator = CreateSimulator();
        simulator.Management.StopAnswer = null;
        var hub = CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForSwitchAsync(hub, 20, 0);
        await WaitForReadyAsync(hub);
        await hub.StartPairingAsync(null, CancellationToken.None).WaitAsync(TestTimeouts.Default);
        var timers = simulator.Time.Timers.Count(timer => timer.DueTime == ZWaveHubOperations.StopTimeout);

        // Act
        var stop = hub.StopPairingAsync(CancellationToken.None);
        await simulator.WaitForStopAsync(AddFunction);
        await simulator.PassAsync(ZWaveHubOperations.StopTimeout, timers + 1);
        await stop.WaitAsync(TestTimeouts.Default);

        // Assert: pairing lasts until the operation ended, as no device was found.
        Assert.Equal(ZWaveHubOperationKind.AddingDevice, hub.CurrentOperation);
        Assert.True(hub.IsPairing);
        simulator.Management.SendCallback(AddFunction, simulator.Management.StopCallbackId, SimulatedNetworkManagement.Done);
        await AsyncTestHelpers.WaitUntilAsync(() => hub.CurrentOperation == ZWaveHubOperationKind.None && hub.IsPairing == false);
    }

    [Fact]
    public async Task WhenAStartAndAStopRace_ThenTheStickIsIdleAfterwards()
    {
        // Arrange
        var simulator = CreateSimulator();
        var hub = CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        for (var round = 0; round < 30; round++)
        {
            await WaitForReadyAsync(hub);
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var start = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() =>
            {
                gate.Task.Wait(TestTimeouts.Default);
                return hub.StartPairingAsync(null, CancellationToken.None);
            });
            var stop = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() =>
            {
                gate.Task.Wait(TestTimeouts.Default);
                return hub.StopPairingAsync(CancellationToken.None);
            });

            // Act
            gate.SetResult();
            await stop.WaitAsync(TestTimeouts.Default);
            var exception = await Record.ExceptionAsync(() => start.WaitAsync(TestTimeouts.Default));
            await hub.StopPairingAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

            // Assert
            Assert.True(exception is null or InvalidOperationException, exception?.ToString());
            Assert.Equal(SimulatedControllerMode.Idle, simulator.Management.Mode);
        }
    }

    [Theory]
    [InlineData(null, SimulatedNetworkManagement.Done, "No device was found.")]
    [InlineData((byte)24, SimulatedNetworkManagement.Done, "The stick reset a device that is not in this network. It can be added now.")]
    [InlineData((byte)20, SimulatedNetworkManagement.Done, "The stick removed a device with number 20, but device 20 is still in this network. It may belong to another network, so nothing was deleted here.")]
    [InlineData((byte)25, SimulatedNetworkManagement.Done, "The stick removed a device with number 25, but device 25 is still in this network. It may belong to another network, so nothing was deleted here.")]
    [InlineData((byte)20, SimulatedNetworkManagement.Failed, "The result is unclear, so nothing was deleted because of it. The hub reads the device list again.")]
    public async Task WhenNoDeviceOfThisNetworkWasSurelyRemoved_ThenTheHubReconnectsAtOnceAndDeletesNothing(byte? reportedId, byte status, string expectedResult)
    {
        // Arrange: the stick lists node 25 without protocol info, so it has no device.
        var simulator = CreateSimulator();
        simulator.AddNetworkNode(25);
        var host = ZWaveTestHost.Create(simulator, configure: hub =>
        {
            hub.HomeId = SimulatedController.HomeId;
            hub.DeviceConfigurations = new() { [20] = new ZWaveDeviceConfiguration { Name = "Plug" } };
        });
        var hub = host.Hub!;
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForReadyAsync(hub);
        var device = hub.Devices[20];

        // Act
        await hub.StartRemovingDeviceAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        if (reportedId is { } nodeId)
        {
            simulator.Management.SendProgress(SimulatedNetworkManagement.NodeFound);
            simulator.Management.SendNodeId(nodeId);
            simulator.Management.SendProgress(status);
        }
        else
        {
            await hub.StopRemovingDeviceAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        }

        await AsyncTestHelpers.WaitUntilAsync(() => simulator.CountConnects() == 2 && hub.OperationBlockedReason is null);

        // Assert
        Assert.Equal(expectedResult, hub.LastOperationResult);
        Assert.Same(device, hub.Devices[20]);
        Assert.Equal("Plug", device.Title);
        Assert.Equal(0, hub.GetDeviceConfigurationVersion(20));
        Assert.Equal(0, host.WriteCount);
        Assert.Equal(TimeSpan.Zero, simulator.Time.Elapsed);
    }

    [Fact]
    public async Task WhenAnOperationRuns_ThenReconnectAndOtherStartsThrow()
    {
        // Arrange
        var simulator = CreateSimulator();
        var hub = CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForReadyAsync(hub);
        await hub.StartRemovingDeviceAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => hub.CurrentOperation == ZWaveHubOperationKind.RemovingDevice);

        // Act
        var reconnect = await Assert.ThrowsAsync<InvalidOperationException>(() => hub.ReconnectAsync(CancellationToken.None));
        var removing = await Assert.ThrowsAsync<InvalidOperationException>(() => hub.StartRemovingDeviceAsync(CancellationToken.None));
        var pairing = await Assert.ThrowsAsync<InvalidOperationException>(() => hub.StartPairingAsync(null, CancellationToken.None));

        // Assert
        Assert.Equal("The hub can't reconnect while a device is added or removed.", reconnect.Message);
        Assert.Equal(hub.OperationBlockedReason, removing.Message);
        Assert.Equal(hub.OperationBlockedReason, pairing.Message);
        Assert.False(hub.StartPairing_IsEnabled || hub.StartRemovingDevice_IsEnabled || hub.StopPairing_IsEnabled);
        Assert.True(hub.StopRemovingDevice_IsEnabled);
        Assert.False(hub.IsPairing);
        Assert.Equal(1, simulator.CountConnects());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenASettingChangesDuringAnOperation_ThenTheHubReconnectsOnlyOnceItEndedWithTheSettingsAtThatTime(bool isAdded)
    {
        // Arrange
        var simulator = CreateSimulator();
        var settings = new List<ZWaveHubSettings>();
        var hub = CreateHub(simulator, hub => hub.TransportFactory = attempt =>
        {
            settings.Add(attempt);
            return simulator;
        });
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForReadyAsync(hub);
        await hub.StartPairingAsync(null, CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Act
        hub.ConfigureLifeline = false;
        await hub.ApplyConfigurationAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        hub.SetWakeUpDestination = false;
        await hub.Devices[20].PingAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        var connectsDuringTheOperation = simulator.CountConnects();
        if (isAdded)
        {
            simulator.FinishAdd(24);
        }
        else
        {
            await hub.StopPairingAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        }

        await AsyncTestHelpers.WaitUntilAsync(() => simulator.CountConnects() == 2 && hub.OperationBlockedReason is null);
        await hub.StartPairingAsync(null, CancellationToken.None).WaitAsync(TestTimeouts.Default);
        await hub.StopPairingAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert: the next operation doesn't reconnect again.
        Assert.False(hub.IsAttemptEnding);
        Assert.Equal(2, simulator.CountConnects());
        Assert.Equal(1, connectsDuringTheOperation);
        Assert.False(settings[^1].ConfigureLifeline || settings[^1].SetWakeUpDestination);
        Assert.Equal(isAdded, hub.Devices.ContainsKey(24));
        Assert.Equal(TimeSpan.Zero, simulator.Time.Elapsed);
    }

    [Fact]
    public async Task WhenTheReconnectAfterAnOperationFails_ThenNothingStartsUntilItWorks()
    {
        // Arrange
        var simulator = CreateSimulator();
        var connects = 0;
        var hub = CreateHub(simulator, hub => hub.TransportFactory = _ => Interlocked.Increment(ref connects) == 2 ? throw new IOException("The port is busy.") : simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForReadyAsync(hub);

        // Act
        await hub.StartRemovingDeviceAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        await hub.StopRemovingDeviceAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => hub.Status == ServiceStatus.Error);
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => hub.StartPairingAsync(null, CancellationToken.None));
        await simulator.PassAsync(ZWaveHub.InitialReconnectDelay);

        // Assert
        await WaitForReadyAsync(hub);
        Assert.Equal("Another operation or the reconnect after it is not complete.", exception.Message);
    }

    [Fact]
    public async Task WhenAnotherOperationStartsBeforeTheSdkKnowsTheFirst_ThenItIsRefused()
    {
        // Arrange: an observer starts a removal once the pairing is reserved, before its start.
        var simulator = CreateSimulator();
        var observer = new WriteObserver(property => property.Subject is ZWaveHub && property.Name == nameof(ZWaveHub.CurrentOperation));
        var hub = CreateHub(simulator, observer);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForReadyAsync(hub);
        Exception? refusal = null;
        observer.Written = () =>
        {
            observer.Written = null;
            refusal = Record.Exception(() => { _ = hub.StartRemovingDeviceAsync(CancellationToken.None); });
        };

        // Act
        await hub.StartPairingAsync(null, CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.IsType<InvalidOperationException>(refusal);
        Assert.Equal((1, 0), (simulator.CountStarts(AddFunction), simulator.CountStarts(RemoveFunction)));
    }

    [Fact]
    public async Task WhenAReconnectWasRequestedButTheConnectionDidNotEnd_ThenAStartIsRefused()
    {
        // Arrange: an observer of the configurations runs under the attempt lock, so the connection can't end meanwhile.
        var simulator = CreateSimulator();
        var observer = new WriteObserver(property => property.Subject is ZWaveHub && property.Name == nameof(ZWaveHub.DeviceConfigurations));
        var hub = CreateHub(simulator, observer);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForReadyAsync(hub);
        Task? start = null;
        var isConnected = false;
        observer.Written = () =>
        {
            observer.Written = null;
            _ = hub.ReconnectAsync(CancellationToken.None);
            isConnected = hub.Controller is not null;
            start = hub.StartPairingAsync(null, CancellationToken.None);
        };

        // Act
        await hub.MergeDeviceConfigurationsAsync(
            new Dictionary<int, ZWaveDeviceConfigurationChange> { [20] = new(new ZWaveDeviceConfiguration { Name = "Plug" }, 0) },
            CancellationToken.None).WaitAsync(TestTimeouts.Default);
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => start ?? Task.CompletedTask);

        // Assert
        Assert.True(isConnected);
        Assert.Equal("The Z-Wave stick is not connected.", exception.Message);
    }

    [Fact]
    public async Task WhenAnOperationIsNotHandledYet_ThenTheNextConnectWaitsForIt()
    {
        // Arrange
        var simulator = CreateSimulator();
        var hub = CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForReadyAsync(hub);
        await hub.StartPairingAsync(null, CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Act: what the background service awaits before it connects again.
        var completion = hub.Operations.CompleteDisconnectAsync();
        var isCompletedBefore = completion.IsCompleted;
        await hub.StopPairingAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Null(await completion.WaitAsync(TestTimeouts.Default));
        Assert.False(isCompletedBefore);
    }

    [Fact]
    public async Task WhenAStartAndASettingsChangeRace_ThenTheStartIsRefusedOrTheReconnectWaits()
    {
        // Arrange
        var simulator = CreateSimulator();
        var hub = CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        for (var round = 0; round < 20; round++)
        {
            await WaitForReadyAsync(hub);
            var connects = simulator.CountConnects();
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var start = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() =>
            {
                gate.Task.Wait(TestTimeouts.Default);
                return hub.StartPairingAsync(null, CancellationToken.None);
            });
            var change = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() =>
            {
                gate.Task.Wait(TestTimeouts.Default);
                hub.ConfigureLifeline = !hub.ConfigureLifeline;
                return hub.ApplyConfigurationAsync(CancellationToken.None);
            });

            // Act
            gate.SetResult();
            await change.WaitAsync(TestTimeouts.Default);
            var exception = await Record.ExceptionAsync(() => start.WaitAsync(TestTimeouts.Default));

            // Assert: a start that was not refused came before the change, whose reconnect waits, or after its reconnect.
            if (exception is null)
            {
                var connectsDuringTheOperation = simulator.CountConnects();
                await hub.Devices[20].PingAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
                Assert.InRange(connectsDuringTheOperation, connects, connects + 1);
                Assert.Equal(connectsDuringTheOperation, simulator.CountConnects());
                Assert.Equal(SimulatedControllerMode.Adding, simulator.Management.Mode);
                await hub.StopPairingAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
            }
            else
            {
                Assert.IsType<InvalidOperationException>(exception);
            }

            await AsyncTestHelpers.WaitUntilAsync(() => simulator.CountConnects() == connects + 1);
            Assert.Equal(SimulatedControllerMode.Idle, simulator.Management.Mode);
        }
    }

    [Fact]
    public async Task WhenTheStickIsDisconnectedDuringAnOperation_ThenTheResultIsUnclearAndTheHubReconnectsAtOnce()
    {
        // Arrange
        var simulator = CreateSimulator();
        var hub = CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForReadyAsync(hub);
        await hub.StartPairingAsync(null, CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Act
        simulator.Stick.Disconnect();
        await AsyncTestHelpers.WaitUntilAsync(() => simulator.CountConnects() == 2 && hub.OperationBlockedReason is null);

        // Assert
        Assert.StartsWith("The result is unclear, so nothing was deleted because of it.", hub.LastOperationResult, StringComparison.Ordinal);
        Assert.Equal(SimulatedControllerMode.Idle, simulator.Management.Mode);
        Assert.Equal(TimeSpan.Zero, simulator.Time.Elapsed);
    }

    [Fact]
    public async Task WhenTheLoggerAndEachObserverOfTheStateThrow_ThenOperationsStillEndWithTheirStateAndTheHubReconnectsAndStops()
    {
        // Arrange
        var simulator = CreateSimulator();
        var observer = new WriteObserver(IsState);
        var hub = CreateHub(simulator, observer, new FailingLogger());
        await hub.StartAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        await WaitForReadyAsync(hub);
        observer.Written = () => throw new InvalidOperationException("The observer failed.");

        // Act
        await hub.StartRemovingDeviceAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => hub is { CurrentOperation: ZWaveHubOperationKind.RemovingDevice, OperationDeadline: not null });
        await hub.StopRemovingDeviceAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => simulator.CountConnects() == 2);
        await WaitForReadyAsync(hub);
        var result = hub.LastOperationResult;
        var isEnabled = hub.StartPairing_IsEnabled;
        await hub.StartPairingAsync(null, CancellationToken.None).WaitAsync(TestTimeouts.Default);
        await hub.StopAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal("No device was found.", result);
        Assert.True(isEnabled);
        Assert.Equal(SimulatedControllerMode.Idle, simulator.Management.Mode);
        Assert.False(simulator.Stick.HasOpenStream);
        Assert.Equal(ServiceStatus.Stopped, hub.Status);
        Assert.Equal(TimeSpan.Zero, simulator.Time.Elapsed);
        hub.Dispose();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenTheLoggerAndEachObserverOfTheStateThrowAsTheConnectionIsLost_ThenTheHubConnectsAgain(bool isOtherNetwork)
    {
        // Arrange
        var simulator = CreateSimulator();
        var observer = new WriteObserver(IsState);
        var hub = CreateHub(simulator, observer, new FailingLogger());
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForReadyAsync(hub);
        observer.Written = () => throw new InvalidOperationException("The observer failed.");

        var device = hub.Devices[20];
        if (isOtherNetwork)
        {
            simulator.Stick.SetResponse(FunctionId.GetControllerId, 0x12, 0x34, 0x56, 0x78, SimulatedController.OwnNodeId);
        }

        // Act
        simulator.Stick.Disconnect();
        await simulator.PassAsync(ZWaveHub.InitialReconnectDelay);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => hub.Controller is not null && simulator.CountConnects() == 2);
        Assert.Equal(isOtherNetwork, hub.Devices[20] != device);
        Assert.Contains(20, hub.NetworkNodeIds);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task WhenTheHubStopsDuringAnOperation_ThenItDoesNotWaitForItAndTheStickIsStopped(bool isRemoving, bool isDeviceFound)
    {
        // Arrange
        var simulator = CreateSimulator();
        var hub = CreateHub(simulator);
        var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForReadyAsync(hub);
        await (isRemoving ? hub.StartRemovingDeviceAsync(CancellationToken.None) : hub.StartPairingAsync(null, CancellationToken.None)).WaitAsync(TestTimeouts.Default);
        if (isDeviceFound)
        {
            simulator.Management.SendProgress(SimulatedNetworkManagement.NodeFound);
            await AsyncTestHelpers.WaitUntilAsync(() => hub.OperationStep == ZWaveNetworkOperationStep.DeviceFound);
        }

        // Act
        await running.DisposeAsync().AsTask().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(SimulatedControllerMode.Idle, simulator.Management.Mode);
        Assert.Equal(TimeSpan.Zero, simulator.Time.Elapsed);
        await AsyncTestHelpers.WaitUntilAsync(() => hub is { CurrentOperation: ZWaveHubOperationKind.None, IsPairing: null });
        Assert.Equal(1, simulator.CountConnects());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenTheContextThatStartedAnOperationIsBlocked_ThenTheHubStillStops(bool isReady)
    {
        // Arrange
        var simulator = CreateSimulator();
        simulator.Management.ReportsReady = isReady;
        var hub = CreateHub(simulator);
        await hub.StartAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        await WaitForReadyAsync(hub);
        var start = Task.CompletedTask;
        await DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new BlockedSynchronizationContext());
            start = hub.StartPairingAsync(null, CancellationToken.None);
        }).WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => simulator.Management.Mode == SimulatedControllerMode.Adding && (!isReady || hub.IsPairing == true));

        // Act
        await hub.StopAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert: the caller's method itself waits for its context.
        Assert.False(start.IsCompleted);
        Assert.Equal(SimulatedControllerMode.Idle, simulator.Management.Mode);
        await AsyncTestHelpers.WaitUntilAsync(() => hub.CurrentOperation == ZWaveHubOperationKind.None);
        hub.Dispose();
    }

    [Fact]
    public async Task WhenTheHomeIdIsMissingOrAnother_ThenNothingCanBeStarted()
    {
        // Arrange
        var simulator = CreateSimulator();
        var hub = CreateHub(simulator, hub => hub.HomeId = 0x12345678);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await AsyncTestHelpers.WaitUntilAsync(() => hub.IsPairing == false);

        // Act
        var mismatch = await Assert.ThrowsAsync<InvalidOperationException>(() => hub.StartPairingAsync(null, CancellationToken.None));
        var isEnabledWithAnotherHomeId = hub.StartPairing_IsEnabled || hub.StartRemovingDevice_IsEnabled;
        hub.HomeId = null;
        var missing = await Assert.ThrowsAsync<InvalidOperationException>(() => hub.StartRemovingDeviceAsync(CancellationToken.None));

        // Assert
        Assert.Equal(hub.OperationBlockedReason, mismatch.Message);
        Assert.Equal(hub.OperationBlockedReason, missing.Message);
        Assert.Contains("another network", missing.Message, StringComparison.Ordinal);
        Assert.False(isEnabledWithAnotherHomeId);
        Assert.Equal(0, simulator.CountStarts(AddFunction) + simulator.CountStarts(RemoveFunction));
    }

    [Fact]
    public async Task WhenTheStickDoesNotConfirmStop_ThenDevicesWorkAndNothingCanBeStartedUntilAReconnect()
    {
        // Arrange
        var simulator = CreateSimulator();
        simulator.Stick.AcknowledgementHandler = static request => request.Function == AddFunction ? FakeAcknowledgement.Nak : null;
        var hub = CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await simulator.PassRetransmissionsAsync();
        var component = await WaitForSwitchAsync(hub, 20, 0);
        await AsyncTestHelpers.WaitUntilAsync(() => hub.OperationBlockedReason == "The stick did not confirm STOP. Reconnect the hub.");

        // Act
        await component.TurnOnAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => hub.StartRemovingDeviceAsync(CancellationToken.None));
        var isPairingWhileBlocked = hub.IsPairing;
        simulator.Stick.AcknowledgementHandler = null;
        await hub.ReconnectAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        await WaitForReadyAsync(hub);

        // Assert
        Assert.Equal("The stick did not confirm STOP. Reconnect the hub.", exception.Message);
        Assert.Null(isPairingWhileBlocked);
        Assert.False(hub.IsPairing);
    }

    [Fact]
    public async Task WhenTheStickDoesNotSupportAnOperation_ThenItIsDisabledAndThrows()
    {
        // Arrange
        var simulator = CreateSimulator();
        SupportOnly(simulator, RemoveFunction);
        var hub = CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForReadyAsync(hub);

        // Act
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => hub.StartPairingAsync(null, CancellationToken.None));

        // Assert
        Assert.Equal("The Z-Wave controller does not support AddNode.", exception.Message);
        await AsyncTestHelpers.WaitUntilAsync(() => hub.StartRemovingDevice_IsEnabled);
        Assert.False(hub.StartPairing_IsEnabled);
    }

    [Theory]
    [InlineData(false, true, ZWaveNetworkManagementState.Ready, false, false, "The Z-Wave stick is not connected.")]
    [InlineData(true, true, null, false, false, "The Z-Wave stick is not connected.")]
    [InlineData(true, false, ZWaveNetworkManagementState.Ready, false, false, "The stick belongs to another network than the configured one, or none is configured.")]
    [InlineData(true, true, ZWaveNetworkManagementState.Blocked, false, true, "The stick did not confirm STOP. Reconnect the hub.")]
    [InlineData(true, true, ZWaveNetworkManagementState.Unavailable, false, false, "The stick does not support it.")]
    [InlineData(true, true, ZWaveNetworkManagementState.Running, false, false, "Another operation or the reconnect after it is not complete.")]
    [InlineData(false, false, null, true, true, "Another operation or the reconnect after it is not complete.")]
    [InlineData(true, true, ZWaveNetworkManagementState.Ready, false, true, "The stick may still remove a failed device. Try again in about 2 minutes.")]
    [InlineData(true, true, ZWaveNetworkManagementState.Ready, false, false, null)]
    public void WhenAConditionIsNotMet_ThenItsReasonIsShown(bool isConnected, bool matchesHomeId, ZWaveNetworkManagementState? state, bool isBusy, bool mayStillRemove, string? expectedReason)
    {
        // Act & Assert
        Assert.Equal(expectedReason, ZWaveHubOperationText.GetBlockedReason(isConnected, matchesHomeId, state, isBusy, mayStillRemove));
    }

    [Theory]
    [InlineData(ZWaveNetworkOperationOutcome.Added, false, true, "Device 24 was added without encryption (no S0/S2).")]
    [InlineData(ZWaveNetworkOperationOutcome.Added, true, true, "Device 24 was added without encryption (no S0/S2). It is a controller, which isn't supported. Remove it again.")]
    [InlineData(ZWaveNetworkOperationOutcome.AlreadyInNetwork, false, true, "Device 24 is already in this network. Nothing was changed. If it doesn't work, use Interview Again.")]
    [InlineData(ZWaveNetworkOperationOutcome.Removed, false, true, "Device 24 was removed.")]
    [InlineData(ZWaveNetworkOperationOutcome.NotRemoved, false, true, "Device 24 was not removed, because it answered or the stick could not remove it.")]
    [InlineData(ZWaveNetworkOperationOutcome.NoDevice, false, false, "No device was found. The stick did not confirm STOP, so devices can be added and removed only once a later connection confirmed it.")]
    public async Task WhenAnOperationEnded_ThenItsTextDescribesTheResult(ZWaveNetworkOperationOutcome outcome, bool isController, bool isStopConfirmed, string expectedText)
    {
        // Arrange
        await using var controller = await CreateSimulator().ConnectAsync().WaitAsync(TestTimeouts.Default);
        var operation = new ZWaveHubOperation(ZWaveHubOperationKind.AddingDevice, controller);

        // Act & Assert
        Assert.Equal(expectedText, ZWaveHubOperationText.GetResult(operation, new ZWaveNetworkOperationResult(outcome, 24, isController, isStopConfirmed)));
    }

    [Theory]
    [InlineData(nameof(ZWaveHub.StartPairingAsync), "Start Pairing", false, typeof(TimeSpan?))]
    [InlineData(nameof(ZWaveHub.StopPairingAsync), "Stop Pairing", false, null)]
    [InlineData(nameof(ZWaveHub.StartRemovingDeviceAsync), "Start Removing Device", true, null)]
    [InlineData(nameof(ZWaveHub.StopRemovingDeviceAsync), "Stop Removing Device", false, null)]
    public void WhenAnOperationIsShown_ThenItHasItsConfirmationAndParameters(string methodName, string title, bool requiresConfirmation, Type? parameterType)
    {
        // Act
        var method = typeof(ZWaveHub).GetMethod(methodName)!;
        var operation = method.GetCustomAttribute<OperationAttribute>()!;

        // Assert
        Assert.Equal(title, operation.Title);
        Assert.Equal(requiresConfirmation, operation.RequiresConfirmation);
        Assert.Equal("Pairing", method.GetCustomAttribute<CategoryAttribute>()!.Category);
        Assert.Equal(parameterType is null ? [typeof(CancellationToken)] : [parameterType, typeof(CancellationToken)], method.GetParameters().Select(parameter => parameter.ParameterType));
        Assert.Equal(requiresConfirmation, operation.Description!.Contains("pages and automations that use this device show or control the new one", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenAnObserverWaitsForAnotherThreadOrThrows_ThenOneThreadWritesTheLastState()
    {
        // Arrange: an observer in the middle of the write, which waits for another thread and throws. That thread needs the
        // attempt lock and asks for the state again, which it must not write itself.
        var simulator = CreateSimulator();
        var observer = new WriteObserver(property => property.Subject is ZWaveHub && property.Name == nameof(ZWaveHub.IsPairing));
        var hub = CreateHub(simulator, observer);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForReadyAsync(hub);
        (bool HasWaited, ZWaveNetworkOperationStep? Step)? observed = null;
        observer.Written = () =>
        {
            if (hub.IsPairing != true || observed is not null)
            {
                return;
            }

            var hasWaited = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() =>
            {
                hub.Operations.RefreshState();
                return hub.ApplyConfigurationAsync(CancellationToken.None);
            }).Wait(TestTimeouts.Default);
            observed = (hasWaited, hub.OperationStep);
            throw new InvalidOperationException("The observer failed.");
        };

        // Act
        await hub.StartPairingAsync(null, CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => hub is { IsPairing: true, OperationStep: ZWaveNetworkOperationStep.WaitingForDevice });
        Assert.Equal((true, ZWaveNetworkOperationStep.Starting), observed);
    }

    [Fact]
    public async Task WhenAnObserverOfTheEndedOperationWaitsForStopPairing_ThenItReturns()
    {
        // Arrange: the SDK refuses the start at once, so the thread that starts pairing also ends and shows it.
        var simulator = CreateSimulator();
        SupportOnly(simulator, RemoveFunction);
        var observer = new WriteObserver(property => property.Subject is ZWaveHub && property.Name == nameof(ZWaveHub.CurrentOperation));
        var hub = CreateHub(simulator, observer);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForReadyAsync(hub);
        Task? stop = null;
        bool? hasStopped = null;
        observer.Written = () =>
        {
            if (hub.CurrentOperation == ZWaveHubOperationKind.AddingDevice)
            {
                stop = hub.StopPairingAsync(CancellationToken.None);
            }
            else
            {
                hasStopped ??= stop?.Wait(TestTimeouts.Default);
            }
        };

        // Act
        var start = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() => hub.StartPairingAsync(null, CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => start.WaitAsync(TestTimeouts.Default + TestTimeouts.Default));

        // Assert
        Assert.True(hasStopped);
    }

    [Fact]
    public async Task WhenPairingIsStoppedBeforeTheStartReachesTheSdk_ThenNothingIsSent()
    {
        // Arrange: an observer stops pairing once it is reserved, before the start.
        var simulator = CreateSimulator();
        var observer = new WriteObserver(property => property.Subject is ZWaveHub && property.Name == nameof(ZWaveHub.CurrentOperation));
        var hub = CreateHub(simulator, observer);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForReadyAsync(hub);
        var stop = Task.CompletedTask;
        observer.Written = () =>
        {
            if (hub.CurrentOperation == ZWaveHubOperationKind.AddingDevice)
            {
                stop = hub.StopPairingAsync(CancellationToken.None);
            }
        };

        // Act
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => hub.StartPairingAsync(null, CancellationToken.None).WaitAsync(TestTimeouts.Default));
        await stop.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal("It was stopped before the stick was ready.", exception.Message);
        Assert.Equal(0, simulator.CountStarts(AddFunction));
    }

    [Fact]
    public async Task WhenPairingIsStoppedAsTheStickBecomesReady_ThenTheOperationEnds()
    {
        // Arrange: after the ACK of the start, the SDK reads the time next for the window when the stick is ready. The start
        // can't be canceled any more then, and the hub doesn't have the operation yet.
        var simulator = CreateSimulator();
        simulator.Management.ReportsReady = false;
        var time = new ObservedTimeProvider(simulator.Time);
        var hub = CreateHub(simulator, hub => hub.TimeProvider = time);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForSwitchAsync(hub, 20, 0);
        await WaitForReadyAsync(hub);
        var timers = simulator.Time.Timers.Count(timer => timer.DueTime == NetworkOperationLimits.Ready);
        var start = hub.StartPairingAsync(null, CancellationToken.None);
        await simulator.Time.WaitForTimerAsync(NetworkOperationLimits.Ready, timers + 1);
        var stop = Task.CompletedTask;
        time.Read = () =>
        {
            time.Read = null;
            stop = hub.StopPairingAsync(CancellationToken.None);
        };

        // Act
        simulator.Management.SendProgress(SimulatedNetworkManagement.LearnReady);
        await start.WaitAsync(TestTimeouts.Default);
        await stop.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(SimulatedControllerMode.Idle, simulator.Management.Mode);
        Assert.Equal(TimeSpan.Zero, simulator.Time.Elapsed);
        await AsyncTestHelpers.WaitUntilAsync(() => hub.LastOperationResult == "No device was found.");
    }

    private sealed class FailingLogger : ILogger<ZWaveHub>
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            throw new InvalidOperationException("The logger failed.");
    }

    /// <summary>Never runs its callbacks, like the context of a UI that is blocked.</summary>
    private sealed class BlockedSynchronizationContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state)
        {
            // Blocked.
        }
    }

    /// <summary>Runs a callback whenever the time is read.</summary>
    private sealed class ObservedTimeProvider(TimeProvider time) : TimeProvider
    {
        public Action? Read { get; set; }

        public override long TimestampFrequency => time.TimestampFrequency;

        public override DateTimeOffset GetUtcNow()
        {
            Read?.Invoke();
            return time.GetUtcNow();
        }

        public override long GetTimestamp() => time.GetTimestamp();

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) => time.CreateTimer(callback, state, dueTime, period);
    }

    private static bool IsState(PropertyReference property) =>
        (property.Subject is ZWaveHub && StateProperties.Contains(property.Name))
        || (property.Subject is ZWaveDevice && property.Name is nameof(ZWaveDevice.Status) or nameof(ZWaveDevice.InterviewStage) or nameof(ZWaveDevice.InterviewOutcome));

    private static SimulatedController CreateSimulator()
    {
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20), SimulatedNodes.BinarySwitch(24));
        simulator.SetNetworkNodes(20);
        return simulator;
    }

    private static void SupportOnly(SimulatedController simulator, byte function)
    {
        var mask = new byte[32];
        mask[(function - 1) / 8] = (byte)(1 << ((function - 1) % 8));
        simulator.Stick.SetResponse(FunctionId.GetSerialApiCapabilities, [0x01, 0x01, 0x00, 0x86, 0x00, 0x01, 0x00, 0x5A, .. mask]);
    }

    private static ZWaveHub CreateHub(SimulatedController simulator, WriteObserver observer, ILogger<ZWaveHub>? logger = null) =>
        ZWaveTestHost.Create(simulator, logger: logger, configure: hub => hub.HomeId = SimulatedController.HomeId, configureContext: context => context.WithService(() => observer, _ => false)).Hub!;

    private static ZWaveHub CreateHub(SimulatedController simulator, Action<ZWaveHub>? configure = null) =>
        ZWaveTestHost.CreateHub(simulator, configure: hub =>
        {
            hub.HomeId = SimulatedController.HomeId;
            configure?.Invoke(hub);
        });
}
