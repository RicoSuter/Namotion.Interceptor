using HomeBlaze.Abstractions.Networking;
using Xunit;

namespace HomeBlaze.Abstractions.Tests;

public class MacAddressComparisonTests
{
    [Theory]
    [InlineData("02:AB:CD:00:00:01", "02:AB:CD:00:00:01")]
    [InlineData("02:ab:cd:00:00:01", "02ABCD000001")]
    [InlineData("02-AB-CD-00-00-01", "02abcd000001")]
    [InlineData("02ab.cd00.0001", "02:AB:CD:00:00:01")]
    [InlineData(" 02:AB:CD:00:00:01 ", "02:AB:CD:00:00:01")]
    public void WhenTheAddressesDifferOnlyInCaseAndSeparators_ThenTheyAreEqual(string macAddress, string otherMacAddress)
    {
        // Act
        var areEqual = MacAddressComparison.AreEqual(macAddress, otherMacAddress);

        // Assert
        Assert.True(areEqual);
    }

    [Theory]
    [InlineData("02:AB:CD:00:00:01", "02:AB:CD:00:00:02")]
    [InlineData("02:AB:CD:00:00:01", "02:AB:CD:00:00")]
    [InlineData(null, "02ABCD000001")]
    [InlineData("02ABCD000001", null)]
    [InlineData(" ", "02ABCD000001")]
    [InlineData(":", "-")]
    [InlineData("::", "--")]
    [InlineData("02:AB:CD:00", "02:AB:CD:00")]
    [InlineData("02:AB-CD:00-00:01", "02:AB:CD:00:00:01")]
    [InlineData("not a mac", "not a mac")]
    public void WhenTheAddressesDifferOrOneIsNotAMacAddress_ThenTheyAreNotEqual(string? macAddress, string? otherMacAddress)
    {
        // Act
        var areEqual = MacAddressComparison.AreEqual(macAddress, otherMacAddress);

        // Assert
        Assert.False(areEqual);
    }
}
