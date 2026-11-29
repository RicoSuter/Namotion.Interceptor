using Namotion.Interceptor.Testing;
using Namotion.ZWave;
using Namotion.ZWave.Tests.Testing.Simulation;

namespace Namotion.Devices.ZWave.Tests;

public class SimulatorHarnessTests
{
    [Fact]
    public async Task WhenTheLinkedSimulatorIsConnected_ThenItListsItsNodes()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));

        // Act
        await using var controller = await simulator.ConnectAsync(new ZWaveControllerOptions { ActiveNodeIds = new HashSet<byte>() }).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(SimulatedController.HomeId, controller.HomeId);
        Assert.Contains((byte)20, controller.Nodes.Keys);
    }
}
