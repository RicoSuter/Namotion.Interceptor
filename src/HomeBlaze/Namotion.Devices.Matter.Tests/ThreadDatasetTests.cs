namespace Namotion.Devices.Matter.Tests;

public class ThreadDatasetTests
{
    [Fact]
    public void WhenDatasetIsValid_ThenPublicValuesAreRead()
    {
        // Act
        var dataset = ThreadDataset.TryParse(FakeThreadBorderRouter.CreateDataset("Home", "1122334455667788"));

        // Assert
        Assert.Equal("Home", dataset!.NetworkName);
        Assert.Equal("1122334455667788", dataset.ExtendedPanId);
    }

    [Theory]
    [InlineData("")]
    [InlineData("zz")]
    [InlineData("020")]
    [InlineData("0208112233")]
    [InlineData("02081122334455667788")]
    public void WhenTextIsNotACompleteDataset_ThenItIsNotRead(string text)
    {
        // Act & Assert
        Assert.Null(ThreadDataset.TryParse(text));
    }

    [Fact]
    public void WhenTextIsLongerThanADataset_ThenItIsNotRead()
    {
        // Act & Assert
        Assert.Null(ThreadDataset.TryParse(new string('0', 512)));
    }

    [Fact]
    public void WhenOnlyTheKeysChange_ThenTheHashChanges()
    {
        // Arrange
        var first = FakeThreadBorderRouter.CreateDataset("Home", "1122334455667788");
        var second = FakeThreadBorderRouter.CreateDataset("Home", "1122334455667788");

        // Act & Assert
        Assert.NotEqual(ThreadDataset.TryParse(first)!.ComputeHash(), ThreadDataset.TryParse(second)!.ComputeHash());
        Assert.Equal(ThreadDataset.TryParse(first)!.ComputeHash(), ThreadDataset.TryParse(first.ToUpperInvariant())!.ComputeHash());
    }

    [Fact]
    public void WhenDatasetIsFormatted_ThenItsTextDoesNotShowTheKeys()
    {
        // Arrange
        var hex = FakeThreadBorderRouter.CreateDataset("Home");

        // Act
        var text = ThreadDataset.TryParse(hex)!.ToString();

        // Assert
        Assert.DoesNotContain(hex, text, StringComparison.OrdinalIgnoreCase);
    }
}
