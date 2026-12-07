using Bunit;
using Microsoft.Extensions.Logging.Abstractions;
using MudBlazor.Services;
using Namotion.Devices.Wallbox.HomeBlaze;
using Xunit;

namespace Namotion.Devices.Wallbox.Tests.Widgets;

public sealed class WallboxChargerEditComponentTests : BunitContext, IAsyncLifetime
{
    public WallboxChargerEditComponentTests()
    {
        Services.AddMudServices(options => options.PopoverOptions.CheckForPopoverProvider = false);
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    public Task InitializeAsync() => Task.CompletedTask;

    // MudBlazor's services only dispose asynchronously, which xUnit 2 calls through IAsyncLifetime alone.
    async Task IAsyncLifetime.DisposeAsync() => await DisposeAsync();

    [Fact]
    public async Task WhenOnlySpacesAreTypedIntoThePassword_ThenSavingKeepsTheStoredOne()
    {
        // Arrange
        var charger = new WallboxCharger(new TestHttpClientFactory(), NullLogger<WallboxCharger>.Instance)
        {
            Email = "owner@example.com",
            Password = "stored-secret",
            SerialNumber = "12345"
        };
        var rendered = Render<WallboxChargerEditComponent>(parameters => parameters.Add(component => component.Subject, charger));

        // Act
        rendered.Find("input[type=password]").Input("   ");
        var isDirty = rendered.Instance.IsDirty;
        await rendered.InvokeAsync(() => rendered.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.False(isDirty);
        Assert.Equal("stored-secret", charger.Password);
    }

    private sealed class TestHttpClientFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new();
    }
}
