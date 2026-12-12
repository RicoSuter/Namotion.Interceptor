using Xunit;

namespace HomeBlaze.Components.Tests;

public class CardSizeTests
{
    [Theory]
    [InlineData("4:3", 4, 3)]
    [InlineData("1:1", 1, 1)]
    [InlineData(" 16 : 9 ", 16, 9)]
    [InlineData("1.85:1", 1.85, 1)]
    public void WhenAspectRatioIsTwoPositiveNumbersWithAColon_ThenItIsParsed(string value, double expectedWidth, double expectedHeight)
    {
        // Act
        var parsed = CardSize.TryParseAspectRatio(value, out var width, out var height);

        // Assert
        Assert.True(parsed);
        Assert.Equal(expectedWidth, width);
        Assert.Equal(expectedHeight, height);
    }

    [Theory]
    [InlineData("4/3")]
    [InlineData("0:1")]
    [InlineData("1:0")]
    [InlineData("-4:3")]
    [InlineData("a:b")]
    [InlineData("4:3:2")]
    [InlineData("4:")]
    [InlineData("")]
    [InlineData("NaN:1")]
    [InlineData("Infinity:1")]
    public void WhenAspectRatioIsNotTwoPositiveNumbersWithAColon_ThenItIsNotParsed(string value)
    {
        // Act
        var parsed = CardSize.TryParseAspectRatio(value, out _, out _);

        // Assert
        Assert.False(parsed);
    }

    [Fact]
    public void WhenNeitherHeightNorAspectRatioIsSet_ThenTheCardHasNoSizeStyle()
    {
        // Act
        var style = CardSize.GetStyle(null, null, out var error);

        // Assert
        Assert.Null(style);
        Assert.Null(error);
    }

    [Fact]
    public void WhenHeightIsSet_ThenTheCardHasThatHeightInPixels()
    {
        // Act
        var style = CardSize.GetStyle(150, null, out var error);

        // Assert
        Assert.Equal("height: 150px", style);
        Assert.Null(error);
    }

    [Fact]
    public void WhenAspectRatioIsSet_ThenTheCardHasThatAspectRatio()
    {
        // Act
        var style = CardSize.GetStyle(null, " 1.5 : 1 ", out var error);

        // Assert
        Assert.Equal("aspect-ratio: 1.5 / 1", style);
        Assert.Null(error);
    }

    [Fact]
    public void WhenHeightAndAspectRatioAreSet_ThenHeightWins()
    {
        // Act
        var style = CardSize.GetStyle(150, "4:3", out var error);

        // Assert
        Assert.Equal("height: 150px", style);
        Assert.Null(error);
    }

    [Fact]
    public void WhenAspectRatioIsInvalid_ThenItIsAnErrorThatNamesTheValue()
    {
        // Act
        var style = CardSize.GetStyle(null, "4/3", out var error);

        // Assert
        Assert.Null(style);
        Assert.Equal("AspectRatio must look like 4:3: 4/3", error);
    }

    [Fact]
    public void WhenAspectRatioIsInvalidAndHeightIsSet_ThenItIsStillAnError()
    {
        // Act
        var style = CardSize.GetStyle(150, "wide", out var error);

        // Assert
        Assert.Null(style);
        Assert.Equal("AspectRatio must look like 4:3: wide", error);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-10)]
    public void WhenHeightIsNotAboveZero_ThenItIsAnErrorThatNamesTheValue(int height)
    {
        // Act
        var style = CardSize.GetStyle(height, null, out var error);

        // Assert
        Assert.Null(style);
        Assert.Equal($"Height must be above 0: {height}", error);
    }

    [Fact]
    public void WhenHeightAndAspectRatioStayTheSame_ThenTheCacheReturnsTheSameStyle()
    {
        // Arrange
        var cache = new CardStyleCache();
        var first = cache.GetStyle(240, null, null, null, out _);

        // Act
        var second = cache.GetStyle(240, null, null, null, out var error);
        var colored = cache.GetStyle(240, null, "Warning", null, out _);
        var textColored = cache.GetStyle(240, null, "Warning", "#000000", out _);
        var changed = cache.GetStyle(null, "4:3", null, null, out _);
        var invalid = cache.GetStyle(null, "wide", null, null, out var invalidError);

        // Assert
        Assert.Same(first, second);
        Assert.Null(error);
        Assert.Equal("height: 240px; background-color: var(--mud-palette-warning)", colored);
        Assert.Equal("height: 240px; background-color: var(--mud-palette-warning); color: #000000; --mud-palette-text-primary: #000000; --mud-palette-text-secondary: color-mix(in srgb, #000000 75%, transparent)", textColored);
        Assert.Equal("aspect-ratio: 4 / 3", changed);
        Assert.Null(invalid);
        Assert.Equal("AspectRatio must look like 4:3: wide", invalidError);
    }
}
