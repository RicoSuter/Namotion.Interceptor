using Bunit;
using HomeBlaze.Components.Tests.Access;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.Shelly.HomeBlaze;
using Xunit;

namespace Namotion.Devices.Shelly.Tests;

public sealed class ShellyDeviceEditComponentTests : WidgetAccessTestBase
{
    public ShellyDeviceEditComponentTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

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

    [Fact]
    public void WhenAScriptIsHidden_ThenTheEditComponentDoesNotShowIt()
    {
        // Arrange
        var device = Attach(new ShellyDevice(new TestHttpClientFactory(), NullLogger<ShellyDevice>.Instance) { HostAddress = "192.168.1.20" });
        device.PhaseNettedEnergyScript = new ShellyScript("Phase netted energy") { StatusMessage = "phase-status" };
        device.BluetoothRelayScript = new ShellyScript("Bluetooth relay") { StatusMessage = "relay-status" };
        Permissions.NotVisible.Add(device.PhaseNettedEnergyScript);

        // Act
        var rendered = Render<ShellyDeviceEditComponent>(parameters => parameters.Add(component => component.Subject, device));

        // Assert
        Assert.DoesNotContain("Phase netted energy script:", rendered.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("phase-status", rendered.Markup, StringComparison.Ordinal);
        Assert.Contains("Bluetooth relay script:", rendered.Markup, StringComparison.Ordinal);
        Assert.Contains("relay-status", rendered.Markup, StringComparison.Ordinal);
    }

    private sealed class TestHttpClientFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new();
    }
}
