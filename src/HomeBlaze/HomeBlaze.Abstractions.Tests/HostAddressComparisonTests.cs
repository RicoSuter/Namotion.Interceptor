using HomeBlaze.Abstractions.Networking;
using Xunit;

namespace HomeBlaze.Abstractions.Tests;

public class HostAddressComparisonTests
{
    [Theory]
    [InlineData("192.0.2.1", "192.0.2.1")]
    [InlineData(" router.local ", "router.local")]
    [InlineData(null, "")]
    [InlineData(null, " ")]
    [InlineData(null, null)]
    public void WhenTheAddressesDifferOnlyInSurroundingWhiteSpace_ThenTheyAreEqual(string? hostAddress, string? otherHostAddress)
    {
        // Act
        var areEqual = HostAddressComparison.AreEqual(hostAddress, otherHostAddress);

        // Assert
        Assert.True(areEqual);
    }

    [Theory]
    [InlineData("192.0.2.1", "192.0.2.2")]
    [InlineData("Router.local", "router.local")]
    [InlineData("192.0.2.1", null)]
    [InlineData("router", "router.local")]
    public void WhenTheAddressesDifferInTextOrCase_ThenTheyAreNotEqual(string? hostAddress, string? otherHostAddress)
    {
        // Act
        var areEqual = HostAddressComparison.AreEqual(hostAddress, otherHostAddress);

        // Assert
        Assert.False(areEqual);
    }
}
