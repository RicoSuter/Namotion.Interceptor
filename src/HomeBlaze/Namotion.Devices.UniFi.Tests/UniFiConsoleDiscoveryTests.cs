using Xunit;

namespace Namotion.Devices.UniFi.Tests;

public class UniFiConsoleDiscoveryTests
{
    // A reply to the discovery request with the addresses and the host name replaced by placeholders: header (version,
    // command, length), then the TLVs MAC address, MAC address with IPv4 address, host name, short model, model,
    // UniFi OS version and Network version.
    private static readonly byte[] ConsoleReply =
    [
        0x01, 0x00, 0x00, 0x46,
        0x01, 0x00, 0x06, 0x00, 0x00, 0x5E, 0x00, 0x53, 0x01,
        0x02, 0x00, 0x0A, 0x00, 0x00, 0x5E, 0x00, 0x53, 0x01, 0x0A, 0x00, 0x00, 0x01,
        0x0B, 0x00, 0x0D, 0x75, 0x6E, 0x69, 0x66, 0x69, 0x2D, 0x63, 0x6F, 0x6E, 0x73, 0x6F, 0x6C, 0x65,
        0x0C, 0x00, 0x04, 0x55, 0x43, 0x47, 0x46,
        0x15, 0x00, 0x04, 0x55, 0x43, 0x47, 0x46,
        0x03, 0x00, 0x05, 0x35, 0x2E, 0x31, 0x2E, 0x39,
        0x16, 0x00, 0x07, 0x31, 0x31, 0x2E, 0x31, 0x2E, 0x36, 0x31
    ];

    [Fact]
    public void WhenAConsoleReplyIsParsed_ThenMacNameModelAndNetworkVersionAreRead()
    {
        // Act
        var reply = UniFiDiscoveryReply.TryParse(ConsoleReply);

        // Assert
        Assert.NotNull(reply);
        Assert.Equal("00:00:5E:00:53:01", reply.MacAddress);
        Assert.Equal("unifi-console", reply.Name);
        Assert.Equal("UCGF", reply.Model);
        Assert.Equal("11.1.61", reply.NetworkVersion);
    }

    [Fact]
    public void WhenAReplyIsTruncatedAtAnyByte_ThenTryParseReturnsNullOrAValidReply()
    {
        for (var length = 0; length < ConsoleReply.Length; length++)
        {
            // Act
            var reply = UniFiDiscoveryReply.TryParse(ConsoleReply.AsSpan(0, length));

            // Assert
            if (reply is not null)
            {
                Assert.Equal("00:00:5E:00:53:01", reply.MacAddress);
            }
        }
    }

    [Fact]
    public void WhenAReplyHasNoNetworkVersion_ThenItIsNotListed()
    {
        // Arrange
        byte[] deviceReply =
        [
            0x01, 0x00, 0x00, 0x10,
            0x01, 0x00, 0x06, 0x00, 0x00, 0x5E, 0x00, 0x53, 0x02,
            0x0C, 0x00, 0x04, 0x55, 0x37, 0x50, 0x50
        ];

        // Act
        var reply = UniFiDiscoveryReply.TryParse(deviceReply);

        // Assert
        Assert.NotNull(reply);
        Assert.Null(reply.NetworkVersion);
        Assert.Null(UniFiConsoleDiscovery.ToResult(reply, System.Net.IPAddress.Parse("10.0.0.2")));
    }

    [Fact]
    public void WhenAConsoleIsAlreadyAdded_ThenTheResultMatchesIt()
    {
        // Arrange
        var result = new UniFiDiscoveredConsole("00:00:5E:00:53:01", "10.0.0.1", "unifi-console", "UCGF", "11.1.61");
        var byMac = new UniFiConsole(Microsoft.Extensions.Logging.Abstractions.NullLogger<UniFiConsole>.Instance) { MacAddress = "00:00:5e:00:53:01" };
        var byHost = new UniFiConsole(Microsoft.Extensions.Logging.Abstractions.NullLogger<UniFiConsole>.Instance) { HostAddress = "10.0.0.1" };
        var other = new UniFiConsole(Microsoft.Extensions.Logging.Abstractions.NullLogger<UniFiConsole>.Instance) { HostAddress = "10.0.0.9" };

        // Act & Assert
        Assert.True(result.Matches(byMac));
        Assert.True(result.Matches(byHost));
        Assert.False(result.Matches(other));
        Assert.Equal("00:00:5E:00:53:01", result.Key);
        Assert.Equal("UCGF, Network 11.1.61, 10.0.0.1", result.Detail);
    }
}
