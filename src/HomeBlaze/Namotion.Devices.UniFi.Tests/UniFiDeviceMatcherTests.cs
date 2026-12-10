using HomeBlaze.Abstractions.Networking;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.UniFi.Tests.Testing;
using Namotion.Interceptor;
using Xunit;

namespace Namotion.Devices.UniFi.Tests;

public sealed class UniFiDeviceMatcherTests : IDisposable
{
    private readonly UniFiConsole _console = new(NullLogger<UniFiConsole>.Instance);

    public void Dispose() => _console.Dispose();

    [Fact]
    public void WhenAnotherRoutersClientReportsTheMacAddress_ThenItDoesNotMatch()
    {
        // Arrange
        var client = CreateClient("AA:AA:AA:00:00:01", "10.0.0.20", "phone");
        var otherRoutersClient = new TestNetworkClient("AA:AA:AA:00:00:01", "10.0.0.20");

        // Act
        var matches = UniFiDeviceMatcher.Match([otherRoutersClient], [client]);

        // Assert
        Assert.Empty(matches);
    }

    [Fact]
    public void WhenADeviceAndAnotherRoutersClientReportTheMacAddressOfAClient_ThenTheDeviceMatches()
    {
        // Arrange
        var client = CreateClient("AA:AA:AA:00:00:01", "10.0.0.20", "plug");
        var device = new TestNetworkDevice("AA:AA:AA:00:00:01");
        var otherRoutersClient = new TestNetworkClient("AA:AA:AA:00:00:01");

        // Act
        var matches = UniFiDeviceMatcher.Match([otherRoutersClient, device], [client]);

        // Assert
        Assert.Same(device, matches[client]);
    }

    [Fact]
    public void WhenASubjectIsBothANetworkClientAndANetworkAdapter_ThenItDoesNotMatch()
    {
        // Arrange
        var client = CreateClient("AA:AA:AA:00:00:01", "10.0.0.20", "phone");
        var misdeclared = new TestNetworkClientAndAdapter("AA:AA:AA:00:00:01");

        // Act
        var matches = UniFiDeviceMatcher.Match([misdeclared], [client]);

        // Assert
        Assert.Empty(matches);
    }

    [Fact]
    public void WhenUniFiClientIsInspected_ThenItIsANetworkClientAndNotANetworkAdapter()
    {
        // Act & Assert
        Assert.True(typeof(INetworkClient).IsAssignableFrom(typeof(UniFiClient)));
        Assert.False(typeof(INetworkAdapter).IsAssignableFrom(typeof(UniFiClient)));
    }

    [Theory]
    [InlineData("AA:AA:AA:00:00:01")]
    [InlineData("aa-aa-aa-00-00-01")]
    [InlineData("aaaa.aa00.0001")]
    [InlineData("AAAAAA000001")]
    public void WhenADeviceReportsTheMacAddressOfAClientInAnyNotation_ThenItMatchesThatClient(string macAddress)
    {
        // Arrange
        var client = CreateClient("AA:AA:AA:00:00:01", "10.0.0.20", "laptop");
        var device = new TestNetworkDevice(macAddress);

        // Act
        var matches = UniFiDeviceMatcher.Match([device], [client]);

        // Assert
        Assert.Same(device, matches[client]);
    }

    [Theory]
    [InlineData("AA:AA:AA:00:00:09")]
    [InlineData("not a MAC address")]
    public void WhenAConnectedDeviceReportsAMacAddressOfNoClient_ThenItMatchesByItsIpAddress(string macAddress)
    {
        // Arrange
        // A device with several interfaces can report the MAC address of another one than the console sees.
        var client = CreateClient("AA:AA:AA:00:00:01", "10.0.0.20", "laptop");
        var device = new TestNetworkDevice(macAddress, "10.0.0.20");

        // Act
        var matches = UniFiDeviceMatcher.Match([device], [client]);

        // Assert
        Assert.Same(device, matches[client]);
    }

    [Fact]
    public void WhenADeviceIsNotConnected_ThenItDoesNotMatchTheClientThatHasItsOldAddressNow()
    {
        // Arrange
        var phone = CreateClient("AA:AA:AA:00:00:03", "10.0.0.20", "phone");
        var device = new TestNetworkDevice(hostAddress: "10.0.0.20") { IsConnected = false };

        // Act
        var matches = UniFiDeviceMatcher.Match([device], [phone]);

        // Assert
        Assert.Empty(matches);
    }

    [Fact]
    public void WhenTwoPresentClientsHaveTheHostName_ThenNeitherMatches()
    {
        // Arrange
        var first = CreateClient("AA:AA:AA:00:00:01", "10.0.0.20", "laptop");
        var second = CreateClient("AA:AA:AA:00:00:02", "10.0.0.21", "laptop");
        var device = new TestNetworkDevice(hostAddress: "laptop.example.lan");

        // Act
        var matches = UniFiDeviceMatcher.Match([device], [first, second]);

        // Assert
        Assert.Empty(matches);
    }

    [Fact]
    public void WhenAClientHasNoIpAddress_ThenItMatchesByItsHostName()
    {
        // Arrange
        var client = CreateClient("AA:AA:AA:00:00:01", null, "laptop");
        var device = new TestNetworkDevice(ipAddress: "10.0.0.20", hostAddress: "laptop");

        // Act
        var matches = UniFiDeviceMatcher.Match([device], [client]);

        // Assert
        Assert.Same(device, matches[client]);
    }

    [Theory]
    [InlineData(null, "10.0.0.20")]
    [InlineData("10.0.0.20", null)]
    [InlineData(null, "10.0.0.20:80")]
    [InlineData(null, "Laptop")]
    [InlineData(null, "laptop.example.lan")]
    [InlineData(null, "laptop:8080")]
    public void WhenADeviceReportsNoMacAddress_ThenItMatchesByIpAddressOrHostName(string? ipAddress, string? hostAddress)
    {
        // Arrange
        var client = CreateClient("AA:AA:AA:00:00:01", "10.0.0.20", "laptop");
        var other = CreateClient("AA:AA:AA:00:00:02", "10.0.0.21", "desktop");
        var device = new TestNetworkDevice(null, ipAddress, hostAddress);

        // Act
        var matches = UniFiDeviceMatcher.Match([device], [client, other]);

        // Assert
        Assert.Equal(client, Assert.Single(matches).Key);
    }

    [Fact]
    public void WhenAnAbsentAndAPresentClientHaveTheIpAddress_ThenThePresentOneMatches()
    {
        // Arrange
        var absent = CreateClient("AA:AA:AA:00:00:01", "10.0.0.20", "old-laptop", isPresent: false);
        var present = CreateClient("AA:AA:AA:00:00:02", "10.0.0.20", "laptop");
        var device = new TestNetworkDevice(hostAddress: "10.0.0.20");

        // Act
        var matches = UniFiDeviceMatcher.Match([device], [absent, present]);

        // Assert
        Assert.Equal(present, Assert.Single(matches).Key);
    }

    [Fact]
    public void WhenTwoAbsentClientsHaveTheIpAddress_ThenNeitherMatches()
    {
        // Arrange
        var first = CreateClient("AA:AA:AA:00:00:01", "10.0.0.20", "laptop", isPresent: false);
        var second = CreateClient("AA:AA:AA:00:00:02", "10.0.0.20", "desktop", isPresent: false);
        var device = new TestNetworkDevice(hostAddress: "10.0.0.20");

        // Act
        var matches = UniFiDeviceMatcher.Match([device], [first, second]);

        // Assert
        Assert.Empty(matches);
    }

    [Fact]
    public void WhenTwoDevicesMatchOneClient_ThenTheClientMatchesNeitherInAnyOrder()
    {
        // Arrange
        var client = CreateClient("AA:AA:AA:00:00:01", "10.0.0.20", "laptop");
        var first = new TestNetworkDevice(hostAddress: "10.0.0.20");
        var second = new TestNetworkDevice(hostAddress: "laptop");
        var third = new TestNetworkDevice(hostAddress: "10.0.0.20");

        // Act
        var forward = UniFiDeviceMatcher.Match([first, second, third], [client]);
        var backward = UniFiDeviceMatcher.Match([third, second, first], [client]);

        // Assert
        Assert.Empty(forward);
        Assert.Empty(backward);
    }

    [Fact]
    public void WhenOneDeviceMatchesByMacAddressAndAnotherByHost_ThenTheMacAddressMatchWins()
    {
        // Arrange
        var client = CreateClient("AA:AA:AA:00:00:01", "10.0.0.20", "laptop");
        var byHost = new TestNetworkDevice(hostAddress: "10.0.0.20");
        var byMacAddress = new TestNetworkDevice("AA:AA:AA:00:00:01");

        // Act
        var matches = UniFiDeviceMatcher.Match([byHost, byMacAddress], [client]);

        // Assert
        Assert.Same(byMacAddress, matches[client]);
    }

    [Fact]
    public void WhenTheSubjectsAreClientsOfTheConsole_ThenTheyAreNeverMatched()
    {
        // Arrange
        var client = CreateClient("AA:AA:AA:00:00:01", "10.0.0.20", "laptop");
        var sameClient = CreateClient("AA:AA:AA:00:00:01", "10.0.0.20", "laptop");

        // Act
        var matches = UniFiDeviceMatcher.Match([sameClient, client], [client]);

        // Assert
        Assert.Empty(matches);
    }

    [Theory]
    [InlineData("10.0.0.20", "10.0.0.20")]
    [InlineData(" 10.0.0.20:80 ", "10.0.0.20")]
    [InlineData("[fe80::1]", "fe80::1")]
    [InlineData("[fe80::1]:1400", "fe80::1")]
    [InlineData("FE80:0:0::1", "fe80::1")]
    [InlineData("::ffff:10.0.0.20", "10.0.0.20")]
    [InlineData("1234", null)]
    [InlineData("1234:80", null)]
    [InlineData("192.168.178", null)]
    [InlineData("laptop", null)]
    [InlineData("laptop.example.lan:80", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void WhenAHostIsNormalizedAsIpAddress_ThenItIsTheCanonicalAddressOrNull(string? host, string? expected)
    {
        // Act
        var ipAddress = UniFiDeviceMatcher.NormalizeIpAddress(host);

        // Assert
        Assert.Equal(expected, ipAddress);
    }

    [Theory]
    [InlineData("Laptop", "laptop")]
    [InlineData("laptop.example.lan", "laptop")]
    [InlineData("laptop:8080", "laptop")]
    [InlineData("1234", "1234")]
    [InlineData("10.0.0.20", null)]
    [InlineData("[fe80::1]:1400", null)]
    [InlineData(" ", null)]
    public void WhenTheLabelOfAHostIsTaken_ThenItIsTheFirstLabelInLowerCaseOrNullForAnIpAddress(string? host, string? expected)
    {
        // Act
        var label = UniFiDeviceMatcher.GetHostLabel(host);

        // Assert
        Assert.Equal(expected, label);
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
        var matches = UniFiDeviceMatcher.Match([device, _console], [client]);

        // Assert
        Assert.Empty(matches);
    }

    private static UniFiClient CreateClient(string macAddress, string? ipAddress, string name, bool isPresent = true) =>
        new(macAddress) { IpAddress = ipAddress, Name = name, IsPresent = isPresent };
}
