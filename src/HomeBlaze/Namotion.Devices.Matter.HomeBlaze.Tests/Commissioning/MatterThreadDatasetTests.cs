using Namotion.Devices.Matter.HomeBlaze.Commissioning;

namespace Namotion.Devices.Matter.HomeBlaze.Tests.Commissioning;

public class MatterThreadDatasetTests
{
    [Theory]
    [InlineData("0e08000000000001", "0e08000000000001")]
    [InlineData(" 0E08 0000\n0000 0001 ", "0E08000000000001")]
    public void WhenDatasetIsHex_ThenWhiteSpaceIsRemoved(string dataset, string expected)
    {
        // Act
        var normalized = MatterThreadDataset.Normalize(dataset);

        // Assert
        Assert.Equal(expected, normalized);
    }

    [Theory]
    [InlineData("0e0")]
    [InlineData("0e08zz")]
    [InlineData("   ")]
    [InlineData(null)]
    public void WhenDatasetIsNoEvenNumberOfHexDigits_ThenItIsRejected(string? dataset)
    {
        // Act
        var normalized = MatterThreadDataset.Normalize(dataset);

        // Assert
        Assert.Null(normalized);
    }
}
