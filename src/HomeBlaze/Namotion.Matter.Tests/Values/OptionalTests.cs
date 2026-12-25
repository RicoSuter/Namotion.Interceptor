using Namotion.Matter.Values;

namespace Namotion.Matter.Tests.Values;

public class OptionalTests
{
    [Fact]
    public void WhenOptionalIsAbsent_ThenItIsTheDefaultAndValueThrows()
    {
        // Arrange
        var absent = Optional<uint?>.Absent;

        // Act & Assert
        Assert.False(absent.IsPresent);
        Assert.Equal(default, absent);
        Assert.Throws<InvalidOperationException>(() => absent.Value);
        Assert.Equal("absent", absent.ToString());
    }

    [Fact]
    public void WhenNullIsAssigned_ThenItIsPresentWithNullAndDiffersFromAbsent()
    {
        // Act
        Optional<uint?> present = null;

        // Assert
        Assert.True(present.IsPresent);
        Assert.Null(present.Value);
        Assert.NotEqual(default, present);
        Assert.Equal(new Optional<uint?>(null), present);
        Assert.Equal("null", present.ToString());
    }

    [Fact]
    public void WhenValueIsAssigned_ThenItIsPresentAndEqualToTheSameValue()
    {
        // Act
        Optional<string?> present = "label";

        // Assert
        Assert.True(present.IsPresent);
        Assert.Equal("label", present.Value);
        Assert.True(present == new Optional<string?>("label"));
        Assert.True(present != new Optional<string?>("other"));
        Assert.Equal(new Optional<string?>("label").GetHashCode(), present.GetHashCode());
    }
}
