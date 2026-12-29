using HomeBlaze.Abstractions.Networking;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.FritzBox.Parsing;
using Namotion.Devices.FritzBox.Tests.Testing;
using Namotion.Devices.Networking.Tests.Testing;
using Xunit;

namespace Namotion.Devices.FritzBox.Tests;

public sealed class FritzBoxDeviceMatcherTests : IDisposable
{
    private readonly FritzBox _router = new(NullLogger<FritzBox>.Instance);

    public void Dispose() => _router.Dispose();

    [Fact]
    public void WhenFritzBoxClientIsInspected_ThenItIsANetworkClientAndNotANetworkAdapter()
    {
        // Act
        var isNetworkClient = typeof(INetworkClient).IsAssignableFrom(typeof(FritzBoxClient));
        var isNetworkAdapter = typeof(INetworkAdapter).IsAssignableFrom(typeof(FritzBoxClient));

        // Assert
        Assert.True(isNetworkClient);
        Assert.False(isNetworkAdapter);
    }

    [Fact]
    public void WhenAConnectedDeviceHasTheHostNameOfAClientAsHostAddress_ThenItMatchesThatClient()
    {
        // Arrange
        var client = CreateClient("AA:AA:AA:00:00:01", null, "laptop");
        var device = new TestNetworkDevice(hostAddress: "laptop.fritz.box");

        // Act
        var matches = FritzBox.DeviceMatcher.Match([device], [client]);

        // Assert
        Assert.Same(device, matches[client]);
    }

    [Fact]
    public void WhenTheSubjectsAreOfTheRouter_ThenTheyAreNeverMatched()
    {
        // Arrange
        var client = CreateClient("AA:AA:AA:00:00:01", "192.168.178.20", "repeater");
        var accessPoint = new FritzBoxAccessPoint("AA:AA:AA:00:00:01") { IpAddress = "192.168.178.20", IsConnected = true };
        _router.HostAddress = "192.168.178.20";
        _router.IsConnected = true;

        // Act
        var matches = FritzBox.DeviceMatcher.Match([accessPoint, _router], [client]);

        // Assert
        Assert.Empty(matches);
    }

    private FritzBoxClient CreateClient(string macAddress, string? ipAddress, string hostName, bool isPresent = true)
    {
        var client = new FritzBoxClient(_router, macAddress);
        client.Update(new HostEntry(macAddress, ipAddress, isPresent, hostName, "Ethernet", null, null, false), null, null);
        return client;
    }
}
