using System.Reflection;
using HomeBlaze.Abstractions.Attributes;
using Namotion.Devices.ZWave.Tests.Testing;
using Namotion.Interceptor;
using Namotion.Interceptor.Testing;
using Namotion.ZWave;
using Namotion.ZWave.SerialApi;
using Namotion.ZWave.Tests.Testing.Simulation;
using static Namotion.Devices.ZWave.Tests.Testing.ZWaveHubWaits;

namespace Namotion.Devices.ZWave.Tests;

/// <summary>Removing a failed device through its own operation, and the setup status of an added one.</summary>
public class ZWaveRemoveFailedDeviceTests
{
    private const string MayStillRemove = "The stick may still remove a failed device. Try again in about 2 minutes.";
    private static readonly TimeSpan RemovalTimeout = TimeSpan.FromSeconds(125);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenAFailedDeviceIsRemoved_ThenItReturnsOnceTheStickAcceptedItAndTheHubDoesTheRest(bool canSleep)
    {
        // Arrange
        var simulator = CreateSimulator(canSleep ? SimulatedNodes.SleepingSensor(25) : SimulatedNodes.Dead(25));
        var hub = CreateHub(simulator);
        hub.DeviceConfigurations = new() { [25] = new ZWaveDeviceConfiguration { Name = "Broken" } };
        await using var running = await ZWaveTestHost.StartAsync(hub);
        var device = await WaitForRemovableAsync(hub);

        // Act
        await device.RemoveFailedDeviceAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => hub is { CurrentOperation: ZWaveHubOperationKind.RemovingFailedDevice, OperationStep: ZWaveNetworkOperationStep.Finishing });
        var isEnabledMeanwhile = device.RemoveFailedDevice_IsEnabled;
        var isPairing = hub.IsPairing;
        simulator.RemoveNetworkNode(25);
        simulator.Management.SendFailedRemovalCallback(1);
        await WaitForReconnectAsync(simulator, hub);

        // Assert
        Assert.False(isEnabledMeanwhile);
        Assert.False(isPairing);
        Assert.Equal("Device 25 was removed.", hub.LastOperationResult);
        Assert.Empty(hub.DeviceConfigurations);
        Assert.False(device.RemoveFailedDevice_IsEnabled);
        await Assert.ThrowsAsync<InvalidOperationException>(() => device.RemoveFailedDeviceAsync(CancellationToken.None));
    }

    [Theory]
    [InlineData(0, "Device 25 was not removed, because it answered or the stick could not remove it.")]
    [InlineData(2, "Device 25 was not removed, because it answered or the stick could not remove it.")]
    [InlineData(1, "The result is unclear, so nothing was deleted because of it. The hub reads the device list again.")]
    public async Task WhenTheStickDoesNotRemoveTheDevice_ThenTheHubReconnectsAndKeepsIt(byte status, string expectedResult)
    {
        // Arrange
        var simulator = CreateSimulator(SimulatedNodes.Dead(25));
        var hub = CreateHub(simulator);
        hub.DeviceConfigurations = new() { [25] = new ZWaveDeviceConfiguration { Name = "Broken" } };
        await using var running = await ZWaveTestHost.StartAsync(hub);
        var device = await WaitForRemovableAsync(hub);

        // Act
        await device.RemoveFailedDeviceAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        simulator.Management.SendFailedRemovalCallback(status);
        await WaitForReconnectAsync(simulator, hub);

        // Assert
        Assert.Equal(expectedResult, hub.LastOperationResult);
        Assert.Same(device, hub.Devices[25]);
        Assert.Equal("Broken", device.Title);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenTheResultIsUnclear_ThenNothingStartsFor125SecondsAndThenItDoesWithoutAReconnect(bool isLost)
    {
        // Arrange
        var simulator = CreateSimulator(SimulatedNodes.Dead(25));
        var hub = CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        var device = await WaitForRemovableAsync(hub);
        await EndUnclearAsync(simulator, hub, device, isLost);

        // Act
        var pairing = await Assert.ThrowsAsync<InvalidOperationException>(() => hub.StartPairingAsync(null, CancellationToken.None));
        var removing = await Assert.ThrowsAsync<InvalidOperationException>(() => hub.StartRemovingDeviceAsync(CancellationToken.None));
        var removingFailed = await Assert.ThrowsAsync<InvalidOperationException>(() => device.RemoveFailedDeviceAsync(CancellationToken.None));
        var isEnabled = hub.StartPairing_IsEnabled || hub.StartRemovingDevice_IsEnabled || device.RemoveFailedDevice_IsEnabled;
        simulator.Time.Advance(RemovalTimeout - TimeSpan.FromMilliseconds(1));
        var reasonBeforeTheEnd = hub.OperationBlockedReason;
        simulator.Time.Advance(TimeSpan.FromMilliseconds(1));
        await AsyncTestHelpers.WaitUntilAsync(() => hub is { StartPairing_IsEnabled: true, StartRemovingDevice_IsEnabled: true } && device.RemoveFailedDevice_IsEnabled);
        await hub.StartPairingAsync(null, CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.All([pairing, removing, removingFailed], exception => Assert.Equal(MayStillRemove, exception.Message));
        Assert.False(isEnabled);
        Assert.Equal(MayStillRemove, reasonBeforeTheEnd);
        Assert.Equal(2, simulator.CountConnects());
        Assert.Equal(1, simulator.CountStarts(FunctionId.AddNodeToNetwork));
        Assert.Equal(0, simulator.Time.CountActiveTimers(RemovalTimeout));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenTheHubIsStoppedAfterAnUnclearResult_ThenItStillWaitsAfterItsNextStartUnlessTheTimePassed(bool isOver)
    {
        // Arrange
        var simulator = CreateSimulator(SimulatedNodes.Dead(25));
        var hub = CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await EndUnclearAsync(simulator, hub, await WaitForRemovableAsync(hub), isLost: true);

        // Act
        await hub.StopAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        if (isOver)
        {
            simulator.Time.Advance(RemovalTimeout);
        }

        await hub.StartAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => simulator.CountConnects() == 3 && hub.IsConnected);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => hub.OperationBlockedReason == (isOver ? null : MayStillRemove));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenTheHubIsDisposed_ThenNoTimerOfTheWaitIsLeft(bool isDisposedDuringTheRemoval)
    {
        // Arrange
        var simulator = CreateSimulator(SimulatedNodes.Dead(25));
        var hub = CreateHub(simulator);
        await hub.StartAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        var device = await WaitForRemovableAsync(hub);
        if (isDisposedDuringTheRemoval)
        {
            await device.RemoveFailedDeviceAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        }
        else
        {
            await EndUnclearAsync(simulator, hub, device, isLost: true);
        }

        var timersBefore = simulator.Time.CountActiveTimers(RemovalTimeout);

        // Act: the background service goes on until it ended.
        var executeTask = hub.ExecuteTask ?? Task.CompletedTask;
        hub.Dispose();
        await executeTask.WaitAsync(TestTimeouts.Default);

        // Assert: the timer before is the one of the SDK during the removal, and otherwise the one of the wait.
        Assert.Equal(1, timersBefore);
        await AsyncTestHelpers.WaitUntilAsync(() => hub.LastOperationResult?.StartsWith("The result is unclear", StringComparison.Ordinal) == true);
        Assert.Equal(0, simulator.Time.CountActiveTimers(RemovalTimeout));
    }

    [Fact]
    public async Task WhenAnUnclearRemovalFinishesAfterTheReconnect_ThenOnlyAnotherReconnectRemovesTheDeviceAndItsDataIsKept()
    {
        // Arrange
        var simulator = CreateSimulator(SimulatedNodes.Dead(25));
        var hub = CreateHub(simulator);
        hub.DeviceConfigurations = new() { [25] = new ZWaveDeviceConfiguration { Name = "Broken" } };
        await using var running = await ZWaveTestHost.StartAsync(hub);
        var device = await WaitForRemovableAsync(hub);
        await EndUnclearAsync(simulator, hub, device, isLost: true);

        // Act: the stick finishes the removal after the new connection read its node list.
        simulator.RemoveNetworkNode(25);
        simulator.Management.SendFailedRemovalCallback(1);
        simulator.Time.Advance(RemovalTimeout);
        await WaitForReadyAsync(hub);
        var pairing = await Assert.ThrowsAsync<InvalidOperationException>(() => hub.StartPairingAsync(null, CancellationToken.None).WaitAsync(TestTimeouts.Default));
        await WaitForReadyAsync(hub);
        var removing = await Assert.ThrowsAsync<InvalidOperationException>(() => hub.StartRemovingDeviceAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default));
        await WaitForReadyAsync(hub);
        var starts = simulator.CountStarts(FunctionId.AddNodeToNetwork) + simulator.CountStarts(FunctionId.RemoveNodeFromNetwork);
        var shown = hub.Devices[25];
        await hub.ReconnectAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => simulator.CountConnects() == 3 && !hub.Devices.ContainsKey(25));
        await WaitForReadyAsync(hub);
        await hub.StartPairingAsync(null, CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.All([pairing, removing], exception => Assert.EndsWith("Reconnect first.", exception.Message, StringComparison.Ordinal));
        Assert.Equal(0, starts);
        Assert.Same(device, shown);
        Assert.Equal(new ZWaveDeviceConfiguration { Name = "Broken" }, hub.DeviceConfigurations[25]);
        Assert.Equal(0, hub.GetDeviceConfigurationVersion(25));
        Assert.Equal(1, simulator.CountStarts(FunctionId.AddNodeToNetwork));
    }

    [Fact]
    public async Task WhenACheckOrTheStickRefusesTheRemoval_ThenTheMessageIsThrownWithoutAReconnect()
    {
        // Arrange
        var simulator = CreateSimulator(SimulatedNodes.Dead(25));
        simulator.Management.FailedNodeIds.Clear();
        var hub = CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        var device = await WaitForRemovableAsync(hub);

        // Act
        var notFailed = await Assert.ThrowsAsync<InvalidOperationException>(() => device.RemoveFailedDeviceAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default));
        simulator.Management.FailedNodeIds.Add(25);
        simulator.Management.FailedRemovalResponse = 0x10;
        await WaitForRemovableAsync(hub);
        var refused = await Assert.ThrowsAsync<ZWaveControllerException>(() => device.RemoveFailedDeviceAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default));
        await WaitForReadyAsync(hub);
        await hub.Devices[20].PingAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Contains("failed list", notFailed.Message, StringComparison.Ordinal);
        Assert.Contains("it is busy", refused.Message, StringComparison.Ordinal);
        Assert.Null(hub.LastOperationResult);
        Assert.Equal(1, simulator.CountConnects());
    }

    [Fact]
    public async Task WhenADeviceIsAlive_ThenItCannotBeRemovedAsFailed()
    {
        // Arrange
        var simulator = CreateSimulator(SimulatedNodes.Dead(25));
        var hub = CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForSwitchAsync(hub, 20, 0);
        await WaitForReadyAsync(hub);

        // Act
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => hub.Devices[20].RemoveFailedDeviceAsync(CancellationToken.None));

        // Assert
        Assert.Equal("Device 20 is neither dead nor asleep, so it can't be removed as a failed device.", exception.Message);
        Assert.False(hub.Devices[20].RemoveFailedDevice_IsEnabled);
        Assert.DoesNotContain(simulator.Stick.ReceivedDataFrames, frame => frame.Function == FunctionId.IsFailedNode);
    }

    [Fact]
    public async Task WhenTheHubReconnectsWhileTheRemovalStarts_ThenItIsRefusedForTheOldController()
    {
        // Arrange: the operation goes on with the old controller after it found its device in the hub.
        var simulator = CreateSimulator(SimulatedNodes.Dead(25));
        var hold = new ReadHold(property => property.Subject is ZWaveHub && property.Name == nameof(ZWaveHub.Devices));
        var host = ZWaveTestHost.Create(simulator, configure: hub => hub.HomeId = SimulatedController.HomeId, configureContext: context => context.WithService(() => hold, _ => false));
        var hub = host.Hub!;
        await using var running = await ZWaveTestHost.StartAsync(hub);
        var device = await WaitForRemovableAsync(hub);
        var removal = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() =>
        {
            hold.Arm();
            return device.RemoveFailedDeviceAsync(CancellationToken.None);
        });
        await hold.Entered.Task.WaitAsync(TestTimeouts.Default);

        // Act
        await hub.ReconnectAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => simulator.CountConnects() == 2 && hub.IsConnected);
        hold.Release.SetResult();
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => removal.WaitAsync(TestTimeouts.Default));

        // Assert
        Assert.Equal("The Z-Wave stick is not connected.", exception.Message);
        Assert.DoesNotContain(simulator.Stick.ReceivedDataFrames, frame => frame.Function == FunctionId.RemoveFailedNode);
    }

    [Fact]
    public void WhenTheOperationIsShown_ThenItAsksForItsConfirmationWithoutParameters()
    {
        // Act
        var method = typeof(ZWaveDevice).GetMethod(nameof(ZWaveDevice.RemoveFailedDeviceAsync))!;
        var operation = method.GetCustomAttribute<OperationAttribute>()!;

        // Assert
        Assert.True(operation.RequiresConfirmation);
        Assert.Equal([typeof(CancellationToken)], method.GetParameters().Select(parameter => parameter.ParameterType));
        Assert.Contains("lost or broken", operation.Description, StringComparison.Ordinal);
        Assert.Contains("use Start Removing Device", operation.Description, StringComparison.Ordinal);
        Assert.Contains("reset it first", operation.Description, StringComparison.Ordinal);
        Assert.Contains("show or control the new one", operation.Description, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenAnAddedDeviceFallsAsleepDuringItsSetup_ThenItsInterviewSaysHowToContinue()
    {
        // Arrange
        var simulator = CreateSimulator(SimulatedNodes.SleepingSensor(25));
        simulator.SetNetworkNodes(20);
        var hub = CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForReadyAsync(hub);

        // Act
        await hub.StartPairingAsync(null, CancellationToken.None).WaitAsync(TestTimeouts.Default);
        simulator.FinishAdd(25);
        await AsyncTestHelpers.WaitUntilAsync(() => hub.Devices.TryGetValue(25, out var device) && device.InterviewMessage is not null);
        var message = hub.Devices[25].InterviewMessage;
        simulator.WakeUp(25);
        await AsyncTestHelpers.WaitUntilAsync(() => hub.Devices[25].InterviewOutcome == ZWaveInterviewOutcome.Complete && !hub.Devices[25].IsBeingSetUp);

        // Assert
        Assert.Equal("Device 25 fell asleep during setup. Wake it, usually by pressing its button.", message);
        Assert.Null(hub.Devices[25].InterviewMessage);
    }

    private static SimulatedController CreateSimulator(SimulatedNode node)
    {
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20), node);
        simulator.Management.FailedNodeIds.Add(25);
        return simulator;
    }

    private static ZWaveHub CreateHub(SimulatedController simulator) =>
        ZWaveTestHost.CreateHub(simulator, configure: hub => hub.HomeId = SimulatedController.HomeId);

    // Ends the removal of device 25 without a clear result, by a lost connection or a callback that doesn't match the node
    // list, and waits until the hub connected again and interviewed every device.
    private static async Task EndUnclearAsync(SimulatedController simulator, ZWaveHub hub, ZWaveDevice device, bool isLost)
    {
        await device.RemoveFailedDeviceAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        if (isLost)
        {
            simulator.Stick.Disconnect();
        }
        else
        {
            simulator.Management.SendFailedRemovalCallback(1);
        }

        await WaitForReconnectAsync(simulator, hub);
        await WaitForSwitchAsync(hub, 20, 0);
        await AsyncTestHelpers.WaitUntilAsync(() => hub.Devices[25].Status == ZWaveNodeStatus.Dead && hub.OperationBlockedReason == MayStillRemove);
    }

    private static Task WaitForReconnectAsync(SimulatedController simulator, ZWaveHub hub) =>
        AsyncTestHelpers.WaitUntilAsync(() => simulator.CountConnects() == 2 && hub is { IsConnected: true, IsReconnectPending: false, CurrentOperation: ZWaveHubOperationKind.None });

    private static Task<ZWaveDevice> WaitForRemovableAsync(ZWaveHub hub) =>
        WaitForAsync(hub, 25, device => device.RemoveFailedDevice_IsEnabled ? device : null);
}
