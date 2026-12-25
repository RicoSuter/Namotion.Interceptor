using Namotion.Devices.Matter.HomeBlaze.Commissioning;

namespace Namotion.Devices.Matter.HomeBlaze.Tests.Commissioning;

public class MatterThreadDatasetTests
{
    [Theory]
    [InlineData("0e08000000000001", "0e08000000000001")]
    [InlineData(" 0E08 0000\n0000 0001 ", "0E08000000000001")]
    [InlineData("0e08000000000001\r\nDone\r\n", "0e08000000000001")]
    [InlineData("0e08 000000000001Done", "0e08000000000001")]
    public void WhenDatasetIsHex_ThenWhiteSpaceAndTheDoneOfOtCtlAreRemoved(string dataset, string expected)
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

    [Theory]
    [InlineData("0e08zz", "may only hold hex digits")]
    [InlineData("Done", "may only hold hex digits")]
    [InlineData("0e0", "two per byte")]
    [InlineData("0e0Done", "two per byte")]
    public void WhenDatasetIsNotValid_ThenTheErrorSaysWhy(string dataset, string expected)
    {
        // Act
        var error = MatterThreadDataset.GetError(dataset);

        // Assert
        Assert.Contains(expected, error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    [InlineData("0e08000000000001\nDone")]
    public void WhenDatasetIsEmptyOrValid_ThenThereIsNoError(string? dataset)
    {
        // Act
        var error = MatterThreadDataset.GetError(dataset);

        // Assert
        Assert.Null(error);
    }
}
