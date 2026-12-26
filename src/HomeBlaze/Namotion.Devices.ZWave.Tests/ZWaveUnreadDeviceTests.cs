using Namotion.Devices.ZWave.Tests.Testing;
using Namotion.Interceptor.Testing;
using Namotion.ZWave;
using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.Network;
using Namotion.ZWave.Tests.Testing.Simulation;
using static Namotion.Devices.ZWave.Tests.Testing.ZWaveHubWaits;

namespace Namotion.Devices.ZWave.Tests;

/// <summary>Tests of what a device whose interview waits for the node says, and whether it is connected.</summary>
public class ZWaveUnreadDeviceTests
{
    private const string AsleepMessage = "HomeBlaze does not know this device yet, because it is asleep. Wake it, usually by pressing its button. Otherwise it is usually read the next time it wakes up by itself.";
    private const string PartlyReadMessage = "This device is not completely read yet, because it is asleep. Wake it, usually by pressing its button. Otherwise it is usually read the next time it wakes up by itself.";
    private const string GivenUpMessage = "HomeBlaze could not read this device after several attempts. Use Interview Again, and wake the device if it runs on a battery.";
    private const string DeadMessage = "This device does not answer. Check that it has power and is in range.";

    // The delays after the failed attempts of an interview.
    private static readonly TimeSpan[] RetryDelays = [TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(20)];
    private static readonly TimeSpan ReportTimeout = new ZWaveControllerOptions().ReportTimeout;

    [Fact]
    public async Task WhenASleepingDeviceWasNeverHeardFrom_ThenItAsksToBeWokenAndIsNotConnectedUntilItWakesUp()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(30));
        var hub = ZWaveTestHost.CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        var device = await WaitForWaitingDeviceAsync(hub, 30, ZWaveNodeStatus.Asleep);
        var before = (device.InterviewMessage, device.IsConnected, device.IconColor);

        // Act
        simulator.WakeUp(30);
        await WaitForAsync(hub, 30, found => found.InterviewOutcome == ZWaveInterviewOutcome.Complete ? found : null);

        // Assert
        Assert.Equal((AsleepMessage, false, "Default"), before);
        Assert.Equal((null, true, "Success"), (device.InterviewMessage, device.IsConnected, device.IconColor));
    }

    [Fact]
    public async Task WhenADeadDeviceWasNeverInterviewed_ThenItSaysThatItDoesNotAnswer()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.Dead(25));
        var hub = ZWaveTestHost.CreateHub(simulator);

        // Act
        await using var running = await ZWaveTestHost.StartAsync(hub);
        var device = await WaitForWaitingDeviceAsync(hub, 25, ZWaveNodeStatus.Dead);

        // Assert
        Assert.Equal(DeadMessage, device.InterviewMessage);
        Assert.False(device.IsConnected);
    }

    [Fact]
    public async Task WhenAnUnreadSleepingDeviceSendsAReport_ThenItIsConnectedAndStillAsksToBeWoken()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(30));
        var hub = ZWaveTestHost.CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        var device = await WaitForWaitingDeviceAsync(hub, 30, ZWaveNodeStatus.Asleep);

        // Act
        simulator.SendCommand(30, new BatteryReport { BatteryLevel = 50 });
        await AsyncTestHelpers.WaitUntilAsync(() => device.LastUpdated is not null && device.IsConnected);

        // Assert
        Assert.Equal(ZWaveNodeStatus.Asleep, device.Status);
        Assert.Equal(AsleepMessage, device.InterviewMessage);
    }

    [Fact]
    public async Task WhenTheHubRestartsWithTheInterviewDataOfASleepingDevice_ThenItIsConnectedWithoutAMessage()
    {
        await RunAfterRestartAsync(static () => SimulatedNodes.SleepingSensor(30), static hub =>
        {
            var device = hub.Devices[30];
            Assert.Equal((ZWaveNodeStatus.Asleep, ZWaveInterviewOutcome.Complete), (device.Status, device.InterviewOutcome));
            Assert.Null(device.InterviewMessage);
            Assert.True(device.IsConnected);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task WhenAKnownSleepingDeviceMustBeReadAgainAfterARestart_ThenItIsConnectedAndAsksToBeWoken()
    {
        // The wake-up destination is another node, so turning the option on interviews the node again after its node information.
        await RunAfterRestartAsync(
            static () => SimulatedNodes.SleepingSensor(30).On<WakeUpIntervalGet>(_ => new WakeUpIntervalReport { Seconds = 3600, NodeId = 9 }),
            static async hub =>
            {
                var device = await WaitForWaitingDeviceAsync(hub, 30, ZWaveNodeStatus.Asleep);
                AssertIsPartlyRead(device);
            });
    }

    [Fact]
    public async Task WhenTheHubRestartsAfterAnInterruptedFirstInterview_ThenTheDeviceStillAsksToBeWoken()
    {
        // Arrange
        var dataDirectory = Directory.CreateTempSubdirectory("zwave-devices-tests-");
        try
        {
            var first = CreateSimulatorWithoutVersions();
            var firstHub = ZWaveTestHost.CreateHub(first, dataDirectory.FullName);
            await using (await ZWaveTestHost.StartAsync(firstHub))
            {
                await InterruptInterviewAfterIdentityAsync(first, firstHub);
            }

            var hub = ZWaveTestHost.CreateHub(CreateSimulatorWithoutVersions(), dataDirectory.FullName, static hub => hub.HomeId = SimulatedController.HomeId);

            // Act
            await using var running = await ZWaveTestHost.StartAsync(hub);
            var device = await WaitForWaitingDeviceAsync(hub, 30, ZWaveNodeStatus.Asleep);

            // Assert
            AssertIsPartlyRead(device);
        }
        finally
        {
            dataDirectory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task WhenTheStickReconnectsAfterAnInterruptedFirstInterview_ThenTheDeviceStillAsksToBeWoken()
    {
        // Arrange
        var dataDirectory = Directory.CreateTempSubdirectory("zwave-devices-tests-");
        try
        {
            var simulator = CreateSimulatorWithoutVersions();
            var hub = ZWaveTestHost.CreateHub(simulator, dataDirectory.FullName);
            await using var running = await ZWaveTestHost.StartAsync(hub);
            await InterruptInterviewAfterIdentityAsync(simulator, hub);

            // Act
            simulator.Stick.Disconnect();
            await AsyncTestHelpers.WaitUntilAsync(() => !hub.IsConnected);
            await simulator.Time.WaitForTimerAsync(ZWaveHub.InitialReconnectDelay);
            simulator.Time.Advance(ZWaveHub.InitialReconnectDelay);
            var device = await WaitForWaitingDeviceAsync(hub, 30, ZWaveNodeStatus.Asleep);

            // Assert
            AssertIsPartlyRead(device);
        }
        finally
        {
            dataDirectory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task WhenTheInterviewOfASleepingDeviceWasGivenUp_ThenItAsksForInterviewAgainWhichReadsItOnceItWakesUp()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(30)) { RejectedRequestNodeInfo = int.MaxValue };
        var hub = ZWaveTestHost.CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForReadyAsync(hub);
        var device = await WaitForWaitingDeviceAsync(hub, 30, ZWaveNodeStatus.Asleep);
        var node = hub.OperationController!.Nodes[30];
        await using (await NodeKeepAwake.AcquireAsync(node.Network, node))
        {
            // Kept awake, so that no attempt waits for the next wake-up.
            simulator.WakeUp(30);
            await AsyncTestHelpers.WaitUntilAsync(() =>
            {
                AdvanceThroughActiveTimer(simulator, RetryDelays);
                return device.InterviewOutcome == ZWaveInterviewOutcome.GivenUp;
            });
        }

        var messageWhenGivenUp = device.InterviewMessage;
        await simulator.AdvanceUntilAsleepAsync(node);
        simulator.RejectedRequestNodeInfo = 0;

        // Act
        await device.ReinterviewAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        await WaitForWaitingDeviceAsync(hub, 30, ZWaveNodeStatus.Asleep);
        var messageWhileWaiting = device.InterviewMessage;
        simulator.WakeUp(30);
        await WaitForAsync(hub, 30, found => found.InterviewOutcome == ZWaveInterviewOutcome.Complete && found.Battery is not null ? found : null);

        // Assert
        Assert.Equal(GivenUpMessage, messageWhenGivenUp);
        Assert.Equal(AsleepMessage, messageWhileWaiting);
        Assert.Null(device.InterviewMessage);
    }

    [Fact]
    public async Task WhenAKnownSleepingDeviceIsInterviewedAgain_ThenItStaysConnectedWithoutAMessage()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(30));
        var hub = ZWaveTestHost.CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForReadyAsync(hub);
        await WaitForWaitingDeviceAsync(hub, 30, ZWaveNodeStatus.Asleep);
        simulator.WakeUp(30);
        var device = await WaitForAsync(hub, 30, found => found.Battery?.BatteryLevel is not null ? found : null);
        await simulator.AdvanceUntilAsleepAsync(hub.OperationController!.Nodes[30]);

        // Act
        await device.ReinterviewAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        await WaitForWaitingDeviceAsync(hub, 30, ZWaveNodeStatus.Asleep);

        // Assert
        Assert.Equal(ZWaveInterviewStage.ProtocolInfo, device.InterviewStage);
        Assert.Null(device.InterviewMessage);
        Assert.True(device.IsConnected);
    }

    [Theory]
    [InlineData(ZWaveInterviewStage.ProtocolInfo, true, AsleepMessage)]
    // The node fell asleep during its first interview, so nothing of it is shown yet.
    [InlineData(ZWaveInterviewStage.NodeInfo, true, AsleepMessage)]
    // Waking the device has no effect while the stick is not connected.
    [InlineData(ZWaveInterviewStage.ProtocolInfo, false, null)]
    public void WhenAnUnreadDeviceIsAsleep_ThenItAsksToBeWokenOnlyWhileTheStickIsConnected(ZWaveInterviewStage stage, bool isHubConnected, string? expectedMessage)
    {
        // Arrange
        var device = TestDevices.CreateDevice();

        // Act
        device.Hub.IsConnected = isHubConnected;
        device.Status = ZWaveNodeStatus.Asleep;
        device.InterviewStage = stage;
        device.InterviewOutcome = ZWaveInterviewOutcome.WaitingForNode;

        // Assert
        Assert.Equal(expectedMessage, device.InterviewMessage);
    }

    private static Task<ZWaveDevice> WaitForWaitingDeviceAsync(ZWaveHub hub, int nodeId, ZWaveNodeStatus status) =>
        WaitForAsync(hub, nodeId, device => device.Status == status && device.InterviewOutcome == ZWaveInterviewOutcome.WaitingForNode ? device : null);

    // The identity is known, but the device got no components yet.
    private static void AssertIsPartlyRead(ZWaveDevice device)
    {
        Assert.NotNull(device.ProductCode);
        Assert.Null(device.Battery);
        Assert.Empty(device.TemperatureSensors);
        Assert.Equal(PartlyReadMessage, device.InterviewMessage);
        Assert.True(device.IsConnected);
    }

    // Only once the timer runs, so that the clock does not expire a request the simulator is still answering.
    private static void AdvanceThroughActiveTimer(SimulatedController simulator, TimeSpan[] dueTimes)
    {
        foreach (var dueTime in dueTimes.Where(dueTime => simulator.Time.CountActiveTimers(dueTime) > 0))
        {
            simulator.Time.Advance(dueTime);
        }
    }

    private static SimulatedController CreateSimulatorWithoutVersions() =>
        new(SimulatedNodes.SleepingSensor(30).On<VersionCommandClassGet>(_ => null));

    // Node 30 falls asleep while the hub waits for the version that it reads after the identity.
    private static async Task InterruptInterviewAfterIdentityAsync(SimulatedController simulator, ZWaveHub hub)
    {
        await WaitForWaitingDeviceAsync(hub, 30, ZWaveNodeStatus.Asleep);
        simulator.WakeUp(30);
        await AsyncTestHelpers.WaitUntilAsync(() => simulator.Nodes[30].Received.Any(item => item.Command is VersionCommandClassGet));
        simulator.Nodes[30].IsAwake = false;
        await AsyncTestHelpers.WaitUntilAsync(() =>
        {
            AdvanceThroughActiveTimer(simulator, [ReportTimeout]);
            return hub.Devices[30] is { Status: ZWaveNodeStatus.Asleep, InterviewOutcome: ZWaveInterviewOutcome.WaitingForNode };
        });
    }

    // Interviews node 30 without changing its wake-up destination, then starts another hub that has its interview data.
    private static async Task RunAfterRestartAsync(Func<SimulatedNode> createNode, Func<ZWaveHub, Task> assert)
    {
        // Arrange
        var dataDirectory = Directory.CreateTempSubdirectory("zwave-devices-tests-");
        try
        {
            var first = new SimulatedController(createNode());
            var firstHub = ZWaveTestHost.CreateHub(first, dataDirectory.FullName, static hub => hub.SetWakeUpDestination = false);
            await using (await ZWaveTestHost.StartAsync(firstHub))
            {
                await WaitForWaitingDeviceAsync(firstHub, 30, ZWaveNodeStatus.Asleep);
                first.WakeUp(30);
                await WaitForAsync(firstHub, 30, device => device.InterviewOutcome == ZWaveInterviewOutcome.Complete ? device : null);
            }

            var hub = ZWaveTestHost.CreateHub(new SimulatedController(createNode()), dataDirectory.FullName, static hub => hub.HomeId = SimulatedController.HomeId);

            // Act
            await using var running = await ZWaveTestHost.StartAsync(hub);
            await AsyncTestHelpers.WaitUntilAsync(() => hub.IsConnected);

            // Assert
            await assert(hub);
        }
        finally
        {
            dataDirectory.Delete(recursive: true);
        }
    }
}
