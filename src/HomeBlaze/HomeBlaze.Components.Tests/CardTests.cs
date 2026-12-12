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
        var style = cache.GetStyle(null, null, null, out var error);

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
        var style = cache.GetStyle(150, null, "Warning 15%", out var error);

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
        var style = cache.GetStyle(null, null, "Warning", out var error);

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
        var style = cache.GetStyle(null, null, "purple", out var error);

        // Assert
        Assert.Null(style);
        Assert.Equal("Unknown color 'purple': use a theme color like Success or Surface 30%, or a CSS color like #ffffff80", error);
    }
}
