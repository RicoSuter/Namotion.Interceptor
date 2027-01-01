using Bunit;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.Components.Dialogs;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;
using Xunit;

namespace HomeBlaze.Components.Tests;

// Owns the bUnit context, see CalculatedValueTests.
public class MethodResultDialogTests : IAsyncLifetime
{
    private readonly BunitContext _context = new();

    public MethodResultDialogTests()
    {
        _context.JSInterop.Mode = JSRuntimeMode.Loose;
        _context.Services.AddMudServices();
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _context.DisposeAsync();

    [Theory]
    [InlineData("image/jpeg")]
    [InlineData("IMAGE/JPEG")]
    public async Task WhenResultIsImage_ThenPictureIsShown(string contentType)
    {
        // Act
        var dialog = await ShowAsync(new Image { Data = new byte[] { 1, 2, 3 }, ContentType = contentType });

        // Assert
        var picture = dialog.Find("img");
        Assert.Equal($"data:{contentType};base64,AQID", picture.GetAttribute("src"));
        Assert.Equal("Capture", picture.GetAttribute("alt"));
        Assert.DoesNotContain("monospace", dialog.Markup);
    }

    [Fact]
    public async Task WhenContentTypeIsNoImage_ThenTypeAndSizeAreShown()
    {
        // Act
        var dialog = await ShowAsync(new Image { Data = new byte[] { 1, 2, 3 }, ContentType = "application/pdf" });

        // Assert
        Assert.Empty(dialog.FindAll("img"));
        Assert.Contains("application/pdf", dialog.Markup);
        Assert.Contains("\"size\": 3", dialog.Find(".mud-paper .mud-typography").TextContent);
    }

    [Fact]
    public async Task WhenImageHasNoData_ThenTypeAndSizeAreShown()
    {
        // Act
        var dialog = await ShowAsync(new Image { Data = ReadOnlyMemory<byte>.Empty, ContentType = "image/jpeg" });

        // Assert
        Assert.Empty(dialog.FindAll("img"));
        Assert.Contains("\"size\": 0", dialog.Find(".mud-paper .mud-typography").TextContent);
    }

    private async Task<IRenderedComponent<MudDialogProvider>> ShowAsync(object result)
    {
        var provider = _context.Render<MudDialogProvider>();
        var dialogService = _context.Services.GetRequiredService<IDialogService>();
        await provider.InvokeAsync(() => MethodResultDialog.ShowAsync(dialogService, "Capture", result));
        return provider;
    }
}
