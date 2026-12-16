using Bunit;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using MudBlazor.Services;
using Namotion.Devices.Philips.Hue.HomeBlaze;
using Namotion.Devices.Philips.Hue.Tests.Testing;
using Namotion.Interceptor.Testing;
using Xunit;

namespace Namotion.Devices.Philips.Hue.Tests;

public sealed class HueBridgeSetupComponentTests : BunitContext, IAsyncLifetime
{
    public HueBridgeSetupComponentTests()
    {
        Services.AddMudServices(options => options.PopoverOptions.CheckForPopoverProvider = false);
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    public Task InitializeAsync() => Task.CompletedTask;

    // MudBlazor's services only dispose asynchronously, which xUnit 2 calls through IAsyncLifetime alone.
    async Task IAsyncLifetime.DisposeAsync() => await DisposeAsync();

    [Fact]
    public async Task WhenTheDiscoveredBridgeHasSurroundingSpaces_ThenRegisteringStoresTheTrimmedBridgeId()
    {
        // Arrange
        await using var server = await StartBridgeServerAsync("001788FFFE1A2B3C");
        var bridge = new HueBridge(NullLogger<HueBridge>.Instance);
        var rendered = RenderSetup(bridge, new HueDiscoveredBridge(" 001788fffe1a2b3c ", server.HostAddress, "Hue"));

        // Act
        await FindRegisterButton(rendered).ClickAsync(new MouseEventArgs());
        rendered.WaitForAssertion(() => Assert.True(rendered.Instance.IsValid), TestTimeouts.Default);
        await rendered.InvokeAsync(() => rendered.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.Equal("001788fffe1a2b3c", bridge.BridgeId);
        Assert.Equal(server.HostAddress, bridge.HostAddress);
        Assert.Equal("new-app-key", bridge.AppKey);
    }

    [Fact]
    public async Task WhenTheBridgeAtTheAddressReportsAnotherBridgeId_ThenRegisteringIsRefused()
    {
        // Arrange
        await using var server = await StartBridgeServerAsync("001788FFFE999999");
        var bridge = new HueBridge(NullLogger<HueBridge>.Instance);
        var rendered = RenderSetup(bridge, new HueDiscoveredBridge("001788fffe1a2b3c", server.HostAddress, "Hue"));

        // Act
        await FindRegisterButton(rendered).ClickAsync(new MouseEventArgs());
        rendered.WaitForAssertion(() => Assert.Contains("Pairing failed", rendered.Markup, StringComparison.Ordinal), TestTimeouts.Default);

        // Assert
        Assert.False(rendered.Instance.IsValid);
        Assert.Equal(["/api/config"], server.Requests.Select(request => request.Path));
    }

    private static Task<FakeHueBridgeServer> StartBridgeServerAsync(string reportedBridgeId) =>
        FakeHueBridgeServer.StartAsync(
            response => response.WriteAsync($$"""{"bridgeid":"{{reportedBridgeId}}"}"""),
            response => response.WriteAsync("""[{"success":{"username":"new-app-key","clientkey":"client-key"}}]"""));

    private IRenderedComponent<HueBridgeSetupComponent> RenderSetup(HueBridge bridge, HueDiscoveredBridge discovered) =>
        Render<HueBridgeSetupComponent>(parameters => parameters
            .Add(component => component.Subject, bridge)
            .Add(component => component.IsCreating, true)
            .Add(component => component.DiscoveryResult, discovered));

    private static AngleSharp.Dom.IElement FindRegisterButton(IRenderedComponent<HueBridgeSetupComponent> rendered) =>
        rendered.FindAll("button").Single(button => button.TextContent.Trim() == "Register");
}
