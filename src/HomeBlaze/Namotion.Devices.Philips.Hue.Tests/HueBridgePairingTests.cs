using Microsoft.AspNetCore.Http;
using Namotion.Devices.Philips.Hue.Tests.Testing;
using Xunit;

namespace Namotion.Devices.Philips.Hue.Tests;

public sealed class HueBridgePairingTests
{
    private const string BridgeId = "001788fffe1a2b3c";

    [Fact]
    public async Task WhenTheBridgeReportsTheBridgeId_ThenPairingReturnsTheNewAppKey()
    {
        // Arrange
        await using var server = await FakeHueBridgeServer.StartAsync(
            response => response.WriteAsync($$"""{"bridgeid":"{{BridgeId.ToUpperInvariant()}}"}"""),
            response => response.WriteAsync("""[{"success":{"username":"new-app-key","clientkey":"client-key"}}]"""));

        // Act
        var appKey = await HueBridgePairing.PairAsync(server.HostAddress, BridgeId, CancellationToken.None);

        // Assert
        Assert.Equal("new-app-key", appKey);
        Assert.Equal(["/api/config", "/api"], server.Requests.Select(request => request.Path));
    }

    [Fact]
    public async Task WhenTheBridgeReportsAnotherBridgeId_ThenPairingIsRefusedWithoutRegistering()
    {
        // Arrange
        await using var server = await FakeHueBridgeServer.StartAsync(
            response => response.WriteAsync("""{"bridgeid":"001788FFFE999999"}"""),
            response => response.WriteAsync("""[{"success":{"username":"new-app-key","clientkey":"client-key"}}]"""));

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => HueBridgePairing.PairAsync(server.HostAddress, BridgeId, CancellationToken.None));
        Assert.Contains("001788FFFE999999", exception.Message, StringComparison.Ordinal);
        Assert.Equal(["/api/config"], server.Requests.Select(request => request.Path));
    }

    [Fact]
    public async Task WhenTheLinkButtonWasNotPressed_ThenPairingFails()
    {
        // Arrange
        await using var server = await FakeHueBridgeServer.StartAsync(
            response => response.WriteAsync($$"""{"bridgeid":"{{BridgeId}}"}"""),
            response => response.WriteAsync("""[{"error":{"type":101,"address":"","description":"link button not pressed"}}]"""));

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => HueBridgePairing.PairAsync(server.HostAddress, BridgeId, CancellationToken.None));
        Assert.Contains("Link button", exception.Message, StringComparison.Ordinal);
    }
}
