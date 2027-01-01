using Namotion.Interceptor.Testing;
using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.Diagnostics;
using Namotion.ZWave.SerialApi;
using Namotion.ZWave.Tests.Testing.Simulation;

namespace Namotion.ZWave.Tests.Diagnostics;

public class SignalStrengthTests
{
    [Fact]
    public async Task WhenTheCallbacksReportMeasuredAndSpecialSignalValues_ThenTheNodeShowsThemAndKeepsItsValueWhenNoneIsAvailable()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20)) { TransmitReport = SimulatedController.CreateTransmitReport(0xB9) };
        await using var controller = await simulator.ConnectWithLinkDiagnosticsAsync().WaitAsync(TestTimeouts.Default);
        var node = controller.Nodes[20];

        // Act
        var measured = await SendAsync(simulator, node, 0xB9);
        var saturated = await SendAsync(simulator, node, 126);
        var noSignal = await SendAsync(simulator, node, 125);
        var unavailable = await SendAsync(simulator, node, 127);

        // Assert
        Assert.Equal(-71, measured.Dbm);
        Assert.False(measured.IsReceiverSaturated);
        Assert.False(measured.IsNoSignalDetected);
        Assert.True(saturated.IsReceiverSaturated);
        Assert.Null(saturated.Dbm);
        Assert.True(noSignal.IsNoSignalDetected);
        Assert.Null(noSignal.Dbm);
        Assert.Equal(noSignal, unavailable);
    }

    [Fact]
    public async Task WhenNetworkManagementIsNotStoppedOnConnect_ThenTheTransmitReportsTheStickSendsAreStillUsed()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20), SimulatedNodes.BinarySwitch(30))
        {
            TransmitReport = SimulatedController.CreateTransmitReport(0xB9, 30)
        };
        // The route the report states, so that the connect's route read cannot replace it with another one.
        simulator.PriorityRoutes[20] = [20, 0x01, 30, 0x00, 0x00, 0x00, 0x03];
        await using var controller = await simulator.ConnectAsync(new ZWaveControllerOptions { ReadLinkDiagnostics = true, StopNetworkManagementOnConnect = false }).WaitAsync(TestTimeouts.Default);
        var node = controller.Nodes[20];

        // Act
        await node.Endpoints[0].SendAsync(new SwitchBinarySet { TargetValue = SwitchBinaryTargetValue.On }).WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => node.LinkStatistics is { LastReadTime: not null });

        // Assert
        Assert.DoesNotContain(simulator.Stick.ReceivedDataFrames, frame => frame.Function == FunctionId.SerialApiSetup);
        Assert.Contains(simulator.Stick.ReceivedDataFrames, frame => frame.Function == FunctionId.GetPriorityRoute);
        var statistics = node.LinkStatistics!.Value;
        Assert.Equal(new ZWaveRoute([30], ZWaveRouteSpeed.Speed100K), statistics.Route);
        Assert.Equal(new ZWaveRssi(-71), statistics.SignalStrength);
    }

    // Sends a command whose callback reports the given acknowledgment signal strength, and returns the node's signal strength.
    private static async Task<ZWaveRssi> SendAsync(SimulatedController simulator, ZWaveNode node, byte ackRssi)
    {
        simulator.TransmitReport = SimulatedController.CreateTransmitReport(ackRssi);
        await node.Endpoints[0].SendAsync(new SwitchBinarySet { TargetValue = SwitchBinaryTargetValue.On }).WaitAsync(TestTimeouts.Default);
        return node.LinkStatistics!.Value.SignalStrength!.Value;
    }
}
