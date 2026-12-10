using HomeBlaze.Abstractions.Networking;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.UniFi.Tests.Testing;
using Xunit;

namespace Namotion.Devices.UniFi.Tests;

public sealed class UniFiDeviceMatcherTests : IDisposable
{
    private readonly UniFiConsole _console = new(NullLogger<UniFiConsole>.Instance);

    public void Dispose() => _console.Dispose();

    [Fact]
    public void WhenUniFiClientIsInspected_ThenItIsANetworkClientAndNotANetworkAdapter()
    {
        // Act & Assert
        Assert.True(typeof(INetworkClient).IsAssignableFrom(typeof(UniFiClient)));
        Assert.False(typeof(INetworkAdapter).IsAssignableFrom(typeof(UniFiClient)));
    }

    [Fact]
    public void WhenAConnectedDeviceHasTheNameOfAClientAsHostAddress_ThenItMatchesThatClient()
    {
        // Arrange
        var client = CreateClient("AA:AA:AA:00:00:01", null, "laptop");
        var device = new TestNetworkDevice(hostAddress: "laptop.example.lan");

        // Act
        var matches = UniFiConsole.DeviceMatcher.Match([device], [client]);

        // Assert
        Assert.Same(device, matches[client]);
    }

    [Fact]
    public void WhenTheSubjectsAreOfTheConsole_ThenTheyAreNeverMatched()
    {
        // Arrange
        var client = CreateClient("AA:AA:AA:00:00:01", "10.0.0.20", "laptop");
        var device = new UniFiDevice("AA:AA:AA:00:00:01") { IpAddress = "10.0.0.20", IsConnected = true };
        _console.HostAddress = "10.0.0.20";
        _console.IsConnected = true;

        // Act
        var matches = UniFiConsole.DeviceMatcher.Match([device, _console], [client]);

        // Assert
        Assert.Empty(matches);
    }

    private static UniFiClient CreateClient(string macAddress, string? ipAddress, string name, bool isPresent = true) =>
        new(macAddress) { IpAddress = ipAddress, Name = name, IsPresent = isPresent };
}
