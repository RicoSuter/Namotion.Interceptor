using MudBlazor;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Parent;
using Xunit;

namespace HomeBlaze.Components.Tests;

public class CardTests
{
    private readonly IInterceptorSubjectContext _context = InterceptorSubjectContext
        .Create()
        .WithFullPropertyTracking()
        .WithRegistry()
        .WithParents()
        .WithLifecycle();

    [Fact]
    public void WhenCardIsCreated_ThenItIsOutlinedWithTheDefaultElevation()
    {
        // Act
        var card = new Card(_context);

        // Assert
        Assert.Equal(2, card.Elevation);
        Assert.True(card.Outlined);
        Assert.Equal(Color.Default, card.IconColor);
        Assert.Null(card.HeaderRight);
    }

    [Fact]
    public void WhenColorIsNotSet_ThenTheCardHasNoStyle()
    {
        // Arrange
        var cache = new CardStyleCache();

        // Act
        var style = cache.GetStyle(null, null, null, null, out var error);

        // Assert
        Assert.Null(style);
        Assert.Null(error);
    }

    [Fact]
    public void WhenColorIsThemeColorWithAlpha_ThenItIsTheBackgroundColor()
    {
        // Arrange
        var cache = new CardStyleCache();

        // Act
        var style = cache.GetStyle(150, null, "Warning 15%", null, out var error);

        // Assert
        Assert.Equal("height: 150px; background-color: color-mix(in srgb, var(--mud-palette-warning) 15%, transparent)", style);
        Assert.Null(error);
    }

    [Fact]
    public void WhenColorIsThemeColor_ThenItsPaletteColorIsTheBackgroundColor()
    {
        // Arrange
        var cache = new CardStyleCache();

        // Act
        var style = cache.GetStyle(null, null, "Warning", null, out var error);

        // Assert
        Assert.Equal("background-color: var(--mud-palette-warning)", style);
        Assert.Null(error);
    }

    [Fact]
    public void WhenColorIsUnknown_ThenItIsAWidgetArgumentError()
    {
        // Arrange
        var cache = new CardStyleCache();

        // Act
        var style = cache.GetStyle(null, null, "purple", null, out var error);

        // Assert
        Assert.Null(style);
        Assert.Equal("Unknown color 'purple': use a theme color like Success or Surface 30%, or a CSS color like #ffffff80", error);
    }

    [Fact]
    public void WhenTextColorIsNotSet_ThenTheCardHasNoTextStyle()
    {
        // Arrange
        var cache = new CardStyleCache();

        // Act
        var style = cache.GetStyle(null, null, "Warning 30%", null, out var error);

        // Assert
        Assert.Equal("background-color: color-mix(in srgb, var(--mud-palette-warning) 30%, transparent)", style);
        Assert.Null(error);
    }

    [Fact]
    public void WhenTextColorIsCssColor_ThenItIsTheColorAndTheThemeTextColorsOfTheCard()
    {
        // Arrange
        var cache = new CardStyleCache();

        // Act
        var style = cache.GetStyle(null, null, null, "#ffffff", out var error);

        // Assert
        Assert.Equal("color: #ffffff; --mud-palette-text-primary: #ffffff; --mud-palette-text-secondary: color-mix(in srgb, #ffffff 75%, transparent)", style);
        Assert.Null(error);
    }

    [Theory]
    [InlineData("Default")]
    [InlineData("Surface")]
    [InlineData("Transparent")]
    public void WhenTextColorHasNoFill_ThenTheCardHasNoTextStyle(string textColor)
    {
        // Arrange
        var cache = new CardStyleCache();

        // Act
        var style = cache.GetStyle(null, null, null, textColor, out var error);

        // Assert
        Assert.Null(style);
        Assert.Null(error);
    }

    [Theory]
    [InlineData("purple")]
    [InlineData("var(--mud-palette-text-primary)")]
    [InlineData("var(--mud-palette-text-secondary)")]
    public void WhenTextColorIsUnknownOrAThemeTextVariable_ThenItIsAWidgetArgumentError(string textColor)
    {
        // Arrange
        var cache = new CardStyleCache();

        // Act
        var style = cache.GetStyle(null, null, "Warning", textColor, out var error);

        // Assert
        Assert.Null(style);
        Assert.Equal($"Unknown color '{textColor}': use a theme color like Success or Surface 30%, or a CSS color like #ffffff80", error);
    }
}
