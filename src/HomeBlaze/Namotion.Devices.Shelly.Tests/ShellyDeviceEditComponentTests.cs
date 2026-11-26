using Bunit;
using Microsoft.Extensions.Logging.Abstractions;
using MudBlazor.Services;
using Namotion.Devices.Shelly.HomeBlaze;
using Xunit;

namespace Namotion.Devices.Shelly.Tests;

public sealed class ShellyDeviceEditComponentTests : BunitContext, IAsyncLifetime
{
    public ShellyDeviceEditComponentTests()
    {
        Services.AddMudServices(options => options.PopoverOptions.CheckForPopoverProvider = false);
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    public Task InitializeAsync() => Task.CompletedTask;

    // MudBlazor's services only dispose asynchronously, which xUnit 2 calls through IAsyncLifetime alone.
    async Task IAsyncLifetime.DisposeAsync() => await DisposeAsync();

    [Fact]
    public async Task WhenTheDeviceHasAPassword_ThenTheFormDoesNotShowItAndSavingKeepsIt()
    {
        // Arrange
        var device = new ShellyDevice(new TestHttpClientFactory(), NullLogger<ShellyDevice>.Instance)
        {
            HostAddress = "192.168.1.20",
            Password = "stored-secret"
        };
        var rendered = Render<ShellyDeviceEditComponent>(parameters => parameters.Add(component => component.Subject, device));

        // Act
        rendered.Find("input[type=text]").Input("Kitchen");
        await rendered.InvokeAsync(() => rendered.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.DoesNotContain("stored-secret", rendered.Markup, StringComparison.Ordinal);
        Assert.Equal("Kitchen", device.Name);
        Assert.Equal("stored-secret", device.Password);
    }

    [Fact]
    public async Task WhenAPasswordIsTyped_ThenSavingReplacesTheStoredOne()
    {
        // Arrange
        var device = new ShellyDevice(new TestHttpClientFactory(), NullLogger<ShellyDevice>.Instance)
        {
            HostAddress = "192.168.1.20",
            Password = "stored-secret"
        };
        var rendered = Render<ShellyDeviceEditComponent>(parameters => parameters.Add(component => component.Subject, device));

        // Act
        rendered.Find("input[type=password]").Input("new-secret");
        await rendered.InvokeAsync(() => rendered.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.Equal("new-secret", device.Password);
    }

    private sealed class TestHttpClientFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new();
    }
}
