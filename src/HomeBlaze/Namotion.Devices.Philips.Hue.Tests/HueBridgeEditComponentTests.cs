using Bunit;
using HomeBlaze.Authorization.Abstractions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MudBlazor.Services;
using Namotion.Devices.Philips.Hue.HomeBlaze;
using Xunit;

namespace Namotion.Devices.Philips.Hue.Tests;

public sealed class HueBridgeEditComponentTests : BunitContext, IAsyncLifetime
{
    public HueBridgeEditComponentTests()
    {
        Services.AddMudServices(options => options.PopoverOptions.CheckForPopoverProvider = false);
        Services.AddSingleton<IUserPermissions>(UnrestrictedPermissions.Instance);
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    public Task InitializeAsync() => Task.CompletedTask;

    // MudBlazor's services only dispose asynchronously, which xUnit 2 calls through IAsyncLifetime alone.
    async Task IAsyncLifetime.DisposeAsync() => await DisposeAsync();

    [Fact]
    public async Task WhenTheBridgeHasAnAppKey_ThenTheFormDoesNotShowItAndSavingKeepsIt()
    {
        // Arrange
        var bridge = CreateBridge("stored-secret");
        var rendered = RenderForm(bridge);
        var isValidBefore = rendered.Instance.IsValid;
        var isDirtyBefore = rendered.Instance.IsDirty;

        // Act
        await rendered.Find("input[type=text]").InputAsync(new ChangeEventArgs { Value = "001788fffe999999" });
        await rendered.InvokeAsync(() => rendered.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.True(isValidBefore);
        Assert.False(isDirtyBefore);
        Assert.Equal(string.Empty, rendered.Find("input[type=password]").GetAttribute("value") ?? string.Empty);
        Assert.Equal("new-password", rendered.Find("input[type=password]").GetAttribute("autocomplete"));
        Assert.DoesNotContain("stored-secret", rendered.Markup, StringComparison.Ordinal);
        Assert.Equal("001788fffe999999", bridge.BridgeId);
        Assert.Equal("stored-secret", bridge.AppKey);
    }

    [Fact]
    public async Task WhenAnAppKeyIsTyped_ThenSavingReplacesTheStoredOneAndEmptiesTheField()
    {
        // Arrange
        var bridge = CreateBridge("stored-secret");
        var rendered = RenderForm(bridge);

        // Act
        await rendered.Find("input[type=password]").InputAsync(new ChangeEventArgs { Value = "new-secret" });
        var isDirty = rendered.Instance.IsDirty;
        await rendered.InvokeAsync(() => rendered.Instance.SaveAsync(CancellationToken.None));
        rendered.Render();

        // Assert
        Assert.True(isDirty);
        Assert.Equal("new-secret", bridge.AppKey);
        Assert.False(rendered.Instance.IsDirty);
        Assert.True(rendered.Instance.IsValid);
        Assert.DoesNotContain("new-secret", rendered.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenTheBridgeHasNoAppKey_ThenOneIsRequired()
    {
        // Arrange
        var bridge = CreateBridge(appKey: null);
        var rendered = RenderForm(bridge);
        var isValidWithout = rendered.Instance.IsValid;

        // Act
        await rendered.Find("input[type=password]").InputAsync(new ChangeEventArgs { Value = "   " });
        var isValidWithSpaces = rendered.Instance.IsValid;
        await rendered.Find("input[type=password]").InputAsync(new ChangeEventArgs { Value = "new-secret" });
        var isValidWithKey = rendered.Instance.IsValid;
        await rendered.InvokeAsync(() => rendered.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.False(isValidWithout);
        Assert.False(isValidWithSpaces);
        Assert.True(isValidWithKey);
        Assert.Equal("new-secret", bridge.AppKey);
    }

    private static HueBridge CreateBridge(string? appKey) =>
        new(NullLogger<HueBridge>.Instance) { BridgeId = "001788fffe1a2b3c", AppKey = appKey };

    private IRenderedComponent<HueBridgeEditComponent> RenderForm(HueBridge bridge) =>
        Render<HueBridgeEditComponent>(parameters => parameters.Add(component => component.Subject, bridge));
}
