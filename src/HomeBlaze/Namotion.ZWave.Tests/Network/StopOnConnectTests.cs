using Namotion.Interceptor.Testing;
using Namotion.ZWave.Network;
using Namotion.ZWave.SerialApi;
using Namotion.ZWave.Tests.Testing;
using Namotion.ZWave.Tests.Testing.Simulation;

namespace Namotion.ZWave.Tests.Network;

public class StopOnConnectTests
{
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(119);

    [Fact]
    public async Task WhenConnected_ThenBothModesAreStoppedAfterTheFunctionMaskAndBeforeTheNodeList()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));

        // Act
        await using var controller = await ConnectAsync(simulator);

        // Assert
        Assert.Equal(
            [
                FunctionId.GetControllerVersion, FunctionId.GetControllerId, FunctionId.GetSerialApiCapabilities,
                FunctionId.AddNodeToNetwork, FunctionId.RemoveNodeFromNetwork,
                FunctionId.GetSerialApiInitData, FunctionId.GetControllerCapabilities,
                FunctionId.GetNodeProtocolInfo, FunctionId.GetNodeProtocolInfo
            ],
            simulator.Stick.ReceivedDataFrames.Select(frame => frame.Function));
        Assert.Equal(new byte[] { 0 }, simulator.GetAllStops(FunctionId.AddNodeToNetwork));
        Assert.Equal(new byte[] { 0 }, simulator.GetAllStops(FunctionId.RemoveNodeFromNetwork));
        Assert.Equal(ZWaveNetworkManagementState.Ready, controller.NetworkManagementState);
    }

    [Fact]
    public async Task WhenTheOptionIsOff_ThenNoStopIsEverSent()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));

        // Act
        await using (var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default))
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => controller.StartAddNodeAsync(Window, onNodeIdAssigned: null));
            await Assert.ThrowsAsync<InvalidOperationException>(() => controller.StartRemoveFailedNodeAsync(20));
        }

        // Assert
        Assert.DoesNotContain(simulator.Stick.ReceivedDataFrames, frame => frame.Function is FunctionId.AddNodeToNetwork or FunctionId.RemoveNodeFromNetwork);
    }

    [Fact]
    public async Task WhenOnlyOneModeIsSupported_ThenOnlyItIsStopped()
    {
        // Arrange
        var simulator = new SimulatedController();
        var mask = new byte[32];
        mask[(FunctionId.RemoveNodeFromNetwork - 1) / 8] = (byte)(1 << ((FunctionId.RemoveNodeFromNetwork - 1) % 8));
        simulator.Stick.SetResponse(FunctionId.GetSerialApiCapabilities, [0x01, 0x01, 0x00, 0x86, 0x00, 0x01, 0x00, 0x5A, .. mask]);

        // Act
        await using var controller = await ConnectAsync(simulator);

        // Assert
        Assert.Empty(simulator.GetAllStops(FunctionId.AddNodeToNetwork));
        Assert.Single(simulator.GetAllStops(FunctionId.RemoveNodeFromNetwork));
        Assert.Equal(ZWaveNetworkManagementState.Ready, controller.NetworkManagementState);
        await Assert.ThrowsAsync<InvalidOperationException>(() => controller.StartAddNodeAsync(Window, onNodeIdAssigned: null));
    }

    [Theory]
    [InlineData(FunctionId.AddNodeToNetwork)]
    [InlineData(FunctionId.RemoveNodeFromNetwork)]
    public async Task WhenAStopIsNotConfirmed_ThenNodesWorkAndOnlyALaterConnectionCanAddAndRemove(byte rejectedFunction)
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        simulator.Stick.AcknowledgementHandler = request => request.Function == rejectedFunction ? FakeAcknowledgement.Nak : null;

        // Act
        var connect = ConnectAsync(simulator);
        await simulator.PassRetransmissionsAsync();
        var first = await connect;
        var firstState = first.NetworkManagementState;
        first.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => first.Nodes[20].InterviewOutcome == ZWaveInterviewOutcome.Complete);
        var exception = await Record.ExceptionAsync(() => first.StartRemoveNodeAsync(Window).WaitAsync(TestTimeouts.Default));
        simulator.Stick.AcknowledgementHandler = null;
        await first.DisposeAsync().AsTask().WaitAsync(TestTimeouts.Default);
        await using var second = await ConnectAsync(simulator);

        // Assert
        Assert.Equal(ZWaveNetworkManagementState.Blocked, firstState);
        Assert.IsType<InvalidOperationException>(exception);
        Assert.Equal(ZWaveNetworkManagementState.Ready, second.NetworkManagementState);
    }

    [Fact]
    public async Task WhenTheStopsTakeTooLong_ThenTheConnectContinuesBlockedAfterFiveSecondsAndTheDisposalStopsBothModes()
    {
        // Arrange: each attempt of the first STOP is answered only with a NAK that comes too late, so the connection works.
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        simulator.Stick.AcknowledgementHandler = request => request.Function == FunctionId.AddNodeToNetwork ? FakeAcknowledgement.NotReceived : null;
        var acknowledgementTimeout = TimeSpan.FromSeconds(6);

        // Act
        var connect = simulator.ConnectAsync(SimulatedOperations.Enabled with { AcknowledgementTimeout = acknowledgementTimeout, MaximumSendAttempts = 2 });
        await AsyncTestHelpers.WaitUntilAsync(() => simulator.GetAllStops(FunctionId.AddNodeToNetwork).Length == 1);
        await simulator.PassAsync(NetworkOperationLimits.StopOnConnect);
        simulator.Stick.SendToHost(FrameHeader.Ack);
        var controller = await connect.WaitAsync(TestTimeouts.Default);
        var state = controller.NetworkManagementState;
        var removeStopsOfTheConnect = simulator.GetAllStops(FunctionId.RemoveNodeFromNetwork);
        simulator.Stick.AcknowledgementHandler = null;
        await controller.DisposeAsync().AsTask().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(ZWaveNetworkManagementState.Blocked, state);
        Assert.Empty(removeStopsOfTheConnect);
        Assert.Equal(new byte[] { 1, 20 }, controller.Nodes.Keys.Order());
        Assert.Equal(new byte[] { 0 }, simulator.GetStops(FunctionId.AddNodeToNetwork));
        Assert.Equal(new byte[] { 0 }, simulator.GetStops(FunctionId.RemoveNodeFromNetwork));
    }

    [Fact]
    public async Task WhenTheControllerDoesNotAnswerTheStopAtAll_ThenTheConnectFailsLikeForAnyOtherRequest()
    {
        // Arrange
        var simulator = new SimulatedController();
        simulator.Stick.AcknowledgementHandler = request => request.Function == FunctionId.AddNodeToNetwork ? FakeAcknowledgement.NotReceived : null;

        // Act
        var connect = simulator.ConnectAsync(SimulatedOperations.Enabled with { MaximumSendAttempts = 1, AcknowledgementTimeout = TimeSpan.FromSeconds(3) });
        await AsyncTestHelpers.WaitUntilAsync(() => simulator.GetAllStops(FunctionId.AddNodeToNetwork).Length == 1);
        await AsyncTestHelpers.WaitUntilAsync(() =>
        {
            // Earlier requests may have started a timer with the same time, so the time advances until the wait for this ACK
            // ended, which fails the connection.
            simulator.Time.Advance(TimeSpan.FromSeconds(1));
            return connect.IsCompleted;
        });

        // Assert
        await Assert.ThrowsAsync<ZWaveConnectionException>(() => connect);
        Assert.False(simulator.Stick.HasOpenStream);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenTheConnectionWasLostInAMode_ThenTheNextConnectStopsItAndReadsTheListAfterwards(bool isRemoving)
    {
        // Arrange: the device joins or leaves when the STOP arrives.
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20), SimulatedNodes.BinarySwitch(24));
        simulator.SetNetworkNodes(20);
        await using (var first = await ConnectAsync(simulator))
        {
            await (isRemoving ? first.StartRemoveNodeAsync(Window) : first.StartAddNodeAsync(Window, onNodeIdAssigned: null)).WaitAsync(TestTimeouts.Default);
            simulator.Stick.Disconnect();

            // Until the driver noticed it, the disposal could still write its STOP.
            await Assert.ThrowsAsync<ZWaveConnectionException>(() => first.Completion.WaitAsync(TestTimeouts.Default));
        }

        var modeBefore = simulator.Management.Mode;
        var handler = simulator.Stick.RequestHandler!;
        simulator.Stick.RequestHandler = request =>
        {
            if (request.Function == FunctionId.RemoveNodeFromNetwork)
            {
                simulator.SetNetworkNodes(isRemoving ? [] : [20, 24]);
            }

            return handler(request);
        };

        // Act
        await using var second = await ConnectAsync(simulator);

        // Assert
        Assert.NotEqual(SimulatedControllerMode.Idle, modeBefore);
        Assert.Equal(SimulatedControllerMode.Idle, simulator.Management.Mode);
        Assert.Equal(isRemoving ? [1] : new byte[] { 1, 20, 24 }, second.Nodes.Keys.Order());
    }

    private static Task<ZWaveController> ConnectAsync(SimulatedController simulator) =>
        simulator.ConnectAsync(SimulatedOperations.Enabled).WaitAsync(TestTimeouts.Default);
}
