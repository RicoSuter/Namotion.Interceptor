using HomeBlaze.Abstractions.Networking;
using Xunit;

namespace HomeBlaze.Abstractions.Tests;

public class MacAddressesTests
{
    [Theory]
    [InlineData("AA:BB:CC:00:11:22", "AA:BB:CC:00:11:22")]
    [InlineData("aa:bb:cc:00:11:22", "AA:BB:CC:00:11:22")]
    [InlineData("  AA:BB:CC:00:11:22 ", "AA:BB:CC:00:11:22")]
    [InlineData("aa-bb-cc-00-11-22", "AA:BB:CC:00:11:22")]
    [InlineData("aabb.cc00.1122", "AA:BB:CC:00:11:22")]
    [InlineData(" aabbcc001122 ", "AA:BB:CC:00:11:22")]
    public void WhenAnAddressIsNormalized_ThenEveryNotationGivesUpperCaseWithColons(string input, string expected)
    {
        // Act
        var normalized = MacAddresses.Normalize(input);

        // Assert
        Assert.Equal(expected, normalized);
    }

    [Theory]
    [InlineData("AA:BB:CC:00:11")]
    [InlineData("AA:BB:CC:00:11:22:33")]
    [InlineData("AABBCC00112233")]
    [InlineData("GG:BB:CC:00:11:22")]
    [InlineData("AA:BB-CC:00-11:22")]
    [InlineData("aabbcc-001122")]
    [InlineData("AA.BB.CC.00.11.22")]
    [InlineData("AA:BB:CC:00:11:22:")]
    [InlineData("AA BB CC 00 11 22")]
    [InlineData("not a mac")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void WhenAnAddressIsNotAMacAddress_ThenItNormalizesToNull(string? input)
    {
        // Act
        var normalized = MacAddresses.Normalize(input);

        // Assert
        Assert.Null(normalized);
    }

    [Fact]
    public void WhenAnAddressIsAlreadyCanonical_ThenTheSameStringIsReturned()
    {
        // Arrange
        var macAddress = string.Concat("AA:BB:CC:", "00:11:22");

        // Act
        var normalized = MacAddresses.Normalize(macAddress);

        // Assert
        Assert.Same(macAddress, normalized);
    }

    [Theory]
    [InlineData("82:00:00:00:00:01", true)]
    [InlineData("32:00:00:00:00:02", true)]
    [InlineData("d6-00-00-00-00-03", true)]
    [InlineData("FE:00:00:00:00:04", true)]
    [InlineData("0200.0000.0005", true)]
    [InlineData("00:00:5E:00:53:01", false)]
    [InlineData("3C:00:00:00:00:05", false)]
    [InlineData("01:00:5E:00:00:01", false)]
    [InlineData("not a mac", false)]
    [InlineData(null, false)]
    public void WhenAnAddressIsChecked_ThenOnlyTheLocallyAdministeredBitMakesItLocallyAdministered(string? input, bool expected)
    {
        // Act
        var isLocallyAdministered = MacAddresses.IsLocallyAdministered(input);

        // Assert
        Assert.Equal(expected, isLocallyAdministered);
    }
}
