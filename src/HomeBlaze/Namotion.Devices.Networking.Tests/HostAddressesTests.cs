using Xunit;

namespace Namotion.Devices.Networking.Tests;

public class HostAddressesTests
{
    [Theory]
    [InlineData("192.168.178.20", "192.168.178.20")]
    [InlineData(" 192.168.178.20:80 ", "192.168.178.20")]
    [InlineData("[fe80::1]", "fe80::1")]
    [InlineData("[fe80::1]:1400", "fe80::1")]
    [InlineData("FE80:0:0::1", "fe80::1")]
    [InlineData("::ffff:192.168.178.20", "192.168.178.20")]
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
        var ipAddress = HostAddresses.NormalizeIpAddress(host);

        // Assert
        Assert.Equal(expected, ipAddress);
    }

    [Theory]
    [InlineData("Laptop", "laptop")]
    [InlineData("laptop.example.lan", "laptop")]
    [InlineData("laptop:8080", "laptop")]
    [InlineData("1234", "1234")]
    [InlineData("192.168.178.20", null)]
    [InlineData("[fe80::1]:1400", null)]
    [InlineData(" ", null)]
    public void WhenTheLabelOfAHostIsTaken_ThenItIsTheFirstLabelInLowerCaseOrNullForAnIpAddress(string? host, string? expected)
    {
        // Act
        var label = HostAddresses.GetHostLabel(host);

        // Assert
        Assert.Equal(expected, label);
    }
}
