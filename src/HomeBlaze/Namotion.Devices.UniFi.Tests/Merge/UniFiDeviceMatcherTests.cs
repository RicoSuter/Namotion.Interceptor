using HomeBlaze.Abstractions.Networking;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.Networking.Tests.Testing;
using Namotion.Devices.UniFi.Merge;
using Namotion.Devices.UniFi.Tests.Testing;
using Xunit;

namespace Namotion.Devices.UniFi.Tests.Merge;

public sealed class UniFiDeviceMatcherTests : IDisposable
{
    private readonly UniFiConsole _console = new(NullLogger<UniFiConsole>.Instance);

    public void Dispose() => _console.Dispose();

    [Fact]
    public void WhenUniFiClientIsInspected_ThenItIsANetworkClientAndNotANetworkAdapter()
    {
        // Act
        var isNetworkClient = typeof(INetworkClient).IsAssignableFrom(typeof(UniFiClient));
        var isNetworkAdapter = typeof(INetworkAdapter).IsAssignableFrom(typeof(UniFiClient));

        // Assert
        Assert.True(isNetworkClient);
        Assert.False(isNetworkAdapter);
    }

    [Fact]
    public void WhenAConnectedDeviceHasTheNameOfAClientAsHostAddress_ThenItMatchesThatClient()
    {
        // Arrange
        var client = CreateClient("AA:AA:AA:00:00:01", null, "laptop");
        var device = new TestNetworkDevice(hostAddress: "laptop.example.lan");

        // Act
        var matches = UniFiClientDeviceLinker.DeviceMatcher.Match([device], [client]);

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
        var matches = UniFiClientDeviceLinker.DeviceMatcher.Match([device, _console], [client]);

        // Assert
        Assert.Empty(matches);
    }

    private static UniFiClient CreateClient(string macAddress, string? ipAddress, string name, bool isPresent = true) =>
        new(macAddress) { IpAddress = ipAddress, Name = name, IsPresent = isPresent };
}
