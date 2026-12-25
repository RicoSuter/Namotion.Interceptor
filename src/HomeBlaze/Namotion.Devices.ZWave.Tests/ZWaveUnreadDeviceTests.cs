using Namotion.Devices.ZWave.Tests.Testing;
using Namotion.Interceptor.Testing;
using Namotion.ZWave;
using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.Tests.Testing.Simulation;
using static Namotion.Devices.ZWave.Tests.Testing.ZWaveHubWaits;

namespace Namotion.Devices.ZWave.Tests;

/// <summary>Tests of what a device whose interview waits for the node says, and whether it is connected.</summary>
public class ZWaveUnreadDeviceTests
{
    private const string AsleepMessage = "HomeBlaze does not know this device yet, because it is asleep. Wake it, usually by pressing its button. Otherwise it is read the next time it wakes up by itself.";
    private const string DeadMessage = "This device does not answer. Check that it has power and is in range.";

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
    public async Task WhenAKnownSleepingDeviceMustBeReadAgainAfterARestart_ThenItIsConnectedWithoutAMessage()
    {
        // The wake-up destination is another node, so turning the option on interviews the node again after its node information.
        await RunAfterRestartAsync(
            static () => SimulatedNodes.SleepingSensor(30).On<WakeUpIntervalGet>(_ => new WakeUpIntervalReport { Seconds = 3600, NodeId = 9 }),
            static async hub =>
            {
                var device = await WaitForWaitingDeviceAsync(hub, 30, ZWaveNodeStatus.Asleep);
                Assert.NotNull(device.ProductCode);
                Assert.Null(device.InterviewMessage);
                Assert.True(device.IsConnected);
            });
    }

    [Fact]
    public async Task WhenAKnownSleepingDeviceIsInterviewedAgain_ThenItStaysConnectedWithoutAMessage()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(30));
        var hub = ZWaveTestHost.CreateHub(simulator);
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForWaitingDeviceAsync(hub, 30, ZWaveNodeStatus.Asleep);
        simulator.WakeUp(30);
        var device = await WaitForAsync(hub, 30, found => found.Battery?.BatteryLevel is not null ? found : null);
        await simulator.AdvanceUntilAsleepAsync(hub.OperationController!.Nodes[30]);
        simulator.Nodes[30].IsAwake = false;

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
