using System.Net;
using HomeBlaze.Services.Clients;

namespace HomeBlaze.Services.Tests.Clients;

public class ClientRequestDetailsTests
{
    [Fact]
    public void WhenTheAddressIsIPv4MappedToIPv6_ThenItIsShownAsIPv4()
    {
        // Act
        var details = ClientRequestDetails.Create(IPAddress.Parse("::ffff:192.168.1.10"), null);

        // Assert
        Assert.Equal("192.168.1.10", details.IpAddress);
    }

    [Fact]
    public void WhenTheAddressIsIPv6_ThenItIsKept()
    {
        // Act
        var details = ClientRequestDetails.Create(IPAddress.Parse("fe80::1"), null);

        // Assert
        Assert.Equal("fe80::1", details.IpAddress);
    }

    [Fact]
    public void WhenThereIsNoAddress_ThenTheIpAddressIsNull()
    {
        // Act
        var details = ClientRequestDetails.Create(null, "Mozilla/5.0");

        // Assert
        Assert.Null(details.IpAddress);
    }

    [Fact]
    public void WhenTheUserAgentHasControlCharacters_ThenTheyAreRemoved()
    {
        // Act
        var details = ClientRequestDetails.Create(null, "Mozilla/5.0\r\n(X11)\u0000");

        // Assert
        Assert.Equal("Mozilla/5.0(X11)", details.UserAgent);
    }

    [Fact]
    public void WhenTheUserAgentIsClean_ThenTheSameInstanceIsKept()
    {
        // Arrange
        var userAgent = new string('a', 20);

        // Act
        var details = ClientRequestDetails.Create(null, userAgent);

        // Assert
        Assert.Same(userAgent, details.UserAgent);
    }

    [Fact]
    public void WhenTheUserAgentIsLongerThan512Characters_ThenItIsCut()
    {
        // Act
        var details = ClientRequestDetails.Create(null, new string('a', 10_000));

        // Assert
        Assert.Equal(ClientRequestDetails.MaximumUserAgentLength, details.UserAgent!.Length);
        Assert.Equal(512, details.UserAgent.Length);
    }

    [Theory]
    [InlineData("")]
    [InlineData("\r\n")]
    [InlineData(null)]
    public void WhenTheUserAgentIsEmptyOrOnlyControlCharacters_ThenItIsNull(string? userAgent)
    {
        // Act
        var details = ClientRequestDetails.Create(null, userAgent);

        // Assert
        Assert.Null(details.UserAgent);
    }
}
