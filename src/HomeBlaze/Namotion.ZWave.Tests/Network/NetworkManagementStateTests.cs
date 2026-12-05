using Namotion.Interceptor.Testing;
using Namotion.ZWave.SerialApi;
using Namotion.ZWave.Tests.Testing.Simulation;

namespace Namotion.ZWave.Tests.Network;

public class NetworkManagementStateTests
{
    private static readonly ZWaveControllerOptions Enabled = new() { StopNetworkManagementOnConnect = true };

    [Theory]
    [InlineData(false, ZWaveNetworkManagementState.Unavailable)]
    [InlineData(true, ZWaveNetworkManagementState.Ready)]
    public async Task WhenTheControllerSupportsEverything_ThenOnlyTheOptionMakesItAvailable(bool isEnabled, ZWaveNetworkManagementState expectedState)
    {
        // Arrange
        var simulator = new SimulatedController();

        // Act
        await using var controller = await simulator.ConnectAsync(new ZWaveControllerOptions { StopNetworkManagementOnConnect = isEnabled }).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(expectedState, controller.NetworkManagementState);
        Assert.True(controller.SupportsAddNode && controller.SupportsRemoveNode && controller.SupportsRemoveFailedNode);
    }

    [Fact]
    public async Task WhenTheControllerSupportsNoOperation_ThenItIsUnavailable()
    {
        // Arrange
        var simulator = new SimulatedController();
        SetFunctions(simulator, FunctionId.SendData);

        // Act
        await using var controller = await simulator.ConnectAsync(Enabled).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(ZWaveNetworkManagementState.Unavailable, controller.NetworkManagementState);
        Assert.False(controller.SupportsAddNode || controller.SupportsRemoveNode || controller.SupportsRemoveFailedNode);
    }

    [Theory]
    [InlineData(FunctionId.RemoveFailedNode)]
    [InlineData(FunctionId.IsFailedNode)]
    public async Task WhenOnlyOneOfTheTwoFunctionsForAFailedNodeIsSupported_ThenItCannotBeRemoved(byte function)
    {
        // Arrange
        var simulator = new SimulatedController();
        SetFunctions(simulator, FunctionId.AddNodeToNetwork, function);

        // Act
        await using var controller = await simulator.ConnectAsync(Enabled).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.True(controller.SupportsAddNode);
        Assert.False(controller.SupportsRemoveNode);
        Assert.False(controller.SupportsRemoveFailedNode);
        Assert.Equal(ZWaveNetworkManagementState.Ready, controller.NetworkManagementState);
    }

    private static void SetFunctions(SimulatedController simulator, params byte[] functions)
    {
        var mask = new byte[32];
        foreach (var function in functions)
        {
            mask[(function - 1) / 8] |= (byte)(1 << ((function - 1) % 8));
        }

        simulator.Stick.SetResponse(FunctionId.GetSerialApiCapabilities, [0x01, 0x01, 0x00, 0x86, 0x00, 0x01, 0x00, 0x5A, .. mask]);
    }
}
