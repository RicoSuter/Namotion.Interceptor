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
        Assert.True(controller.Network.Info.HasTransmitReports);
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
        // Without route reads, so that the route can only come from the report.
        simulator.Unlist(FunctionId.GetPriorityRoute, FunctionId.GetRoutingInfo);
        await using var controller = await simulator.ConnectAsync(new ZWaveControllerOptions { ReadLinkDiagnostics = true, StopNetworkManagementOnConnect = false }).WaitAsync(TestTimeouts.Default);
        var node = controller.Nodes[20];

        // Act
        await node.Endpoints[0].SendAsync(new SwitchBinarySet { TargetValue = SwitchBinaryTargetValue.On }).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.DoesNotContain(simulator.Stick.ReceivedDataFrames, frame => frame.Function == FunctionId.SerialApiSetup);
        Assert.False(controller.Network.Info.HasTransmitReports);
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
