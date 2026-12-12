using Bunit;
using HomeBlaze.Authorization.Abstractions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MudBlazor.Services;
using Namotion.Devices.Philips.Hue.HomeBlaze;
using Namotion.Devices.Philips.Hue.Tests.Testing;
using Namotion.Interceptor;
using Namotion.Interceptor.Interceptors;
using Namotion.Interceptor.Testing;
using Xunit;

namespace Namotion.Devices.Philips.Hue.Tests;

public sealed class HueBridgeEditComponentTests : BunitContext, IAsyncLifetime
{
    public HueBridgeEditComponentTests()
    {
        Services.AddMudServices(options => options.PopoverOptions.CheckForPopoverProvider = false);
        Services.AddSingleton<IUserPermissions>(FixedPermissions.Unrestricted);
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
        await rendered.Find("input[type=text]").InputAsync(new ChangeEventArgs { Value = "001788FFFE1A2B3C" });
        await rendered.InvokeAsync(() => rendered.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.True(isValidBefore);
        Assert.False(isDirtyBefore);
        Assert.Equal(string.Empty, rendered.Find("input[type=password]").GetAttribute("value") ?? string.Empty);
        Assert.Equal("new-password", rendered.Find("input[type=password]").GetAttribute("autocomplete"));
        Assert.DoesNotContain("stored-secret", rendered.Markup, StringComparison.Ordinal);
        Assert.Equal("001788FFFE1A2B3C", bridge.BridgeId);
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

    [Fact]
    public async Task WhenTheHostAddressChanges_ThenSavingRemovesTheStoredAppKeyBeforeItWritesTheHost()
    {
        // Arrange
        var bridge = CreateBridge("stored-secret");
        var recorder = new AppKeyAtHostAddressWriteRecorder();
        ((IInterceptorSubject)bridge).Context.AddService<IWriteInterceptor>(recorder);
        var rendered = RenderForm(bridge);

        // Act
        await rendered.FindAll("input[type=text]")[1].InputAsync(new ChangeEventArgs { Value = "192.0.2.11" });
        var isValidWithoutKey = rendered.Instance.IsValid;
        var markupWithoutKey = rendered.Markup;
        await rendered.Find("input[type=password]").InputAsync(new ChangeEventArgs { Value = "new-secret" });
        await rendered.InvokeAsync(() => rendered.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.False(isValidWithoutKey);
        Assert.Contains("the host address or bridge ID has changed", markupWithoutKey, StringComparison.Ordinal);
        Assert.Equal([null], recorder.AppKeys);
        Assert.Equal("192.0.2.11", bridge.HostAddress);
        Assert.Equal("new-secret", bridge.AppKey);
    }

    [Fact]
    public async Task WhenTheHostAddressChangesWhileTheDialogIsOpen_ThenANewAppKeyIsSavedOnlyWithTheShownHost()
    {
        // Arrange
        var bridge = CreateBridge("stored-secret");
        var rendered = RenderForm(bridge);
        bridge.HostAddress = "192.0.2.19";
        var recorder = new AppKeyAtHostAddressWriteRecorder();
        ((IInterceptorSubject)bridge).Context.AddService<IWriteInterceptor>(recorder);

        // Act
        var isValidWithoutKey = rendered.Instance.IsValid;
        await rendered.Find("input[type=password]").InputAsync(new ChangeEventArgs { Value = "new-secret" });
        await rendered.InvokeAsync(() => rendered.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.False(isValidWithoutKey);
        Assert.Equal([null], recorder.AppKeys);
        Assert.Equal("192.0.2.10", bridge.HostAddress);
        Assert.Equal("new-secret", bridge.AppKey);
    }

    [Fact]
    public async Task WhenTheHostAddressChangesAndTheBridgeIsPaired_ThenSavingStoresTheNewAppKeyWithTheNewHost()
    {
        // Arrange
        await using var server = await StartBridgeServerAsync("001788FFFE1A2B3C");
        var bridge = CreateBridge("stored-secret");
        var recorder = new AppKeyAtHostAddressWriteRecorder();
        ((IInterceptorSubject)bridge).Context.AddService<IWriteInterceptor>(recorder);
        var rendered = RenderForm(bridge);

        // Act
        await rendered.FindAll("input[type=text]")[1].InputAsync(new ChangeEventArgs { Value = server.HostAddress });
        await FindPairButton(rendered).ClickAsync(new MouseEventArgs());
        rendered.WaitForAssertion(() => Assert.Contains("Paired with the bridge", rendered.Markup, StringComparison.Ordinal), TestTimeouts.Default);
        var isValid = rendered.Instance.IsValid;
        await rendered.InvokeAsync(() => rendered.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.True(isValid);
        Assert.DoesNotContain("new-app-key", rendered.Markup, StringComparison.Ordinal);
        Assert.Equal([null], recorder.AppKeys);
        Assert.Equal(server.HostAddress, bridge.HostAddress);
        Assert.Equal("new-app-key", bridge.AppKey);
    }

    [Fact]
    public async Task WhenTheBridgeAtTheHostReportsAnotherBridgeId_ThenPairingIsRefused()
    {
        // Arrange
        await using var server = await StartBridgeServerAsync("001788FFFE999999");
        var bridge = CreateBridge("stored-secret");
        var rendered = RenderForm(bridge);

        // Act
        await rendered.FindAll("input[type=text]")[1].InputAsync(new ChangeEventArgs { Value = server.HostAddress });
        await FindPairButton(rendered).ClickAsync(new MouseEventArgs());
        rendered.WaitForAssertion(() => Assert.Contains("Pairing failed", rendered.Markup, StringComparison.Ordinal), TestTimeouts.Default);
        await rendered.InvokeAsync(() => rendered.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.False(rendered.Instance.IsValid);
        Assert.Contains("001788FFFE999999", rendered.Markup, StringComparison.Ordinal);
        Assert.Equal(["/api/config"], server.Requests.Select(request => request.Path));
        Assert.Equal("192.0.2.10", bridge.HostAddress);
        Assert.Equal("stored-secret", bridge.AppKey);
    }

    [Fact]
    public async Task WhenTheHostAddressChangesAfterPairing_ThenThePairedAppKeyIsNotUsed()
    {
        // Arrange
        await using var server = await StartBridgeServerAsync("001788FFFE1A2B3C");
        var bridge = CreateBridge("stored-secret");
        var rendered = RenderForm(bridge);
        await rendered.FindAll("input[type=text]")[1].InputAsync(new ChangeEventArgs { Value = server.HostAddress });
        await FindPairButton(rendered).ClickAsync(new MouseEventArgs());
        rendered.WaitForAssertion(() => Assert.Contains("Paired with the bridge", rendered.Markup, StringComparison.Ordinal), TestTimeouts.Default);

        // Act
        await rendered.FindAll("input[type=text]")[1].InputAsync(new ChangeEventArgs { Value = "192.0.2.11" });
        var isValid = rendered.Instance.IsValid;
        await rendered.InvokeAsync(() => rendered.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.False(isValid);
        Assert.Equal("192.0.2.10", bridge.HostAddress);
        Assert.Equal("stored-secret", bridge.AppKey);
    }

    [Fact]
    public async Task WhenTheBridgeIdChangesAfterPairing_ThenThePairedAppKeyIsNotUsed()
    {
        // Arrange
        await using var server = await StartBridgeServerAsync("001788FFFE1A2B3C");
        var bridge = CreateBridge("stored-secret");
        var rendered = RenderForm(bridge);
        await rendered.FindAll("input[type=text]")[1].InputAsync(new ChangeEventArgs { Value = server.HostAddress });
        await PairAsync(rendered);

        // Act
        await rendered.FindAll("input[type=text]")[0].InputAsync(new ChangeEventArgs { Value = "001788fffe999999" });
        var isValid = rendered.Instance.IsValid;

        // Assert
        Assert.False(isValid);
    }

    [Fact]
    public async Task WhenAnAppKeyIsTypedAfterPairing_ThenSavingStoresTheTypedKey()
    {
        // Arrange
        await using var server = await StartBridgeServerAsync("001788FFFE1A2B3C");
        var bridge = CreateBridge("stored-secret");
        var rendered = RenderForm(bridge);
        await rendered.FindAll("input[type=text]")[1].InputAsync(new ChangeEventArgs { Value = server.HostAddress });
        await PairAsync(rendered);

        // Act
        await rendered.Find("input[type=password]").InputAsync(new ChangeEventArgs { Value = "typed-secret" });
        await rendered.InvokeAsync(() => rendered.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.Equal("typed-secret", bridge.AppKey);
    }

    [Fact]
    public async Task WhenTheAppKeyIsKept_ThenPairingReplacesItOnSave()
    {
        // Arrange
        await using var server = await StartBridgeServerAsync("001788FFFE1A2B3C");
        var bridge = CreateBridge("stored-secret");
        bridge.HostAddress = server.HostAddress;
        var rendered = RenderForm(bridge);

        // Act
        await PairAsync(rendered);
        await rendered.InvokeAsync(() => rendered.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.Equal(server.HostAddress, bridge.HostAddress);
        Assert.Equal("new-app-key", bridge.AppKey);
    }

    [Fact]
    public async Task WhenTheBridgeIdHasATrailingSpace_ThenPairingSucceedsAndSavingStoresItTrimmed()
    {
        // Arrange
        await using var server = await StartBridgeServerAsync("001788FFFE1A2B3C");
        var bridge = CreateBridge("stored-secret");
        var rendered = RenderForm(bridge);

        // Act
        await rendered.FindAll("input[type=text]")[0].InputAsync(new ChangeEventArgs { Value = "001788fffe1a2b3c " });
        await rendered.FindAll("input[type=text]")[1].InputAsync(new ChangeEventArgs { Value = server.HostAddress });
        await PairAsync(rendered);
        await rendered.InvokeAsync(() => rendered.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.Equal("001788fffe1a2b3c", bridge.BridgeId);
        Assert.Equal("new-app-key", bridge.AppKey);
    }

    [Fact]
    public async Task WhenTheBridgeIdChanges_ThenANewAppKeyIsRequiredAndTheStoredOneIsRemovedFirst()
    {
        // Arrange
        var bridge = CreateBridge("stored-secret");
        var recorder = new AppKeyAtHostAddressWriteRecorder(nameof(HueBridge.BridgeId));
        ((IInterceptorSubject)bridge).Context.AddService<IWriteInterceptor>(recorder);
        var rendered = RenderForm(bridge);

        // Act
        await rendered.FindAll("input[type=text]")[0].InputAsync(new ChangeEventArgs { Value = "001788FFFE1A2B3C" });
        var isValidWithOnlyTheCaseChanged = rendered.Instance.IsValid;
        await rendered.FindAll("input[type=text]")[0].InputAsync(new ChangeEventArgs { Value = "001788fffe999999" });
        var isValidWithoutKey = rendered.Instance.IsValid;
        var markupWithoutKey = rendered.Markup;
        await rendered.Find("input[type=password]").InputAsync(new ChangeEventArgs { Value = "new-secret" });
        await rendered.InvokeAsync(() => rendered.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.True(isValidWithOnlyTheCaseChanged);
        Assert.False(isValidWithoutKey);
        Assert.Contains("bridge ID has changed", markupWithoutKey, StringComparison.Ordinal);
        Assert.Equal([null], recorder.AppKeys);
        Assert.Equal("001788fffe999999", bridge.BridgeId);
        Assert.Equal("new-secret", bridge.AppKey);
    }

    private static async Task PairAsync(IRenderedComponent<HueBridgeEditComponent> rendered)
    {
        await FindPairButton(rendered).ClickAsync(new MouseEventArgs());
        rendered.WaitForAssertion(() => Assert.Contains("Paired with the bridge", rendered.Markup, StringComparison.Ordinal), TestTimeouts.Default);
    }

    private static Task<FakeHueBridgeServer> StartBridgeServerAsync(string reportedBridgeId) =>
        FakeHueBridgeServer.StartAsync(
            response => response.WriteAsync($$"""{"bridgeid":"{{reportedBridgeId}}"}"""),
            response => response.WriteAsync("""[{"success":{"username":"new-app-key","clientkey":"client-key"}}]"""));

    private static AngleSharp.Dom.IElement FindPairButton(IRenderedComponent<HueBridgeEditComponent> rendered) =>
        rendered.FindAll("button").Single(button => button.TextContent.Trim() == "Pair");

    private static HueBridge CreateBridge(string? appKey) =>
        new(NullLogger<HueBridge>.Instance) { BridgeId = "001788fffe1a2b3c", HostAddress = "192.0.2.10", AppKey = appKey };

    private IRenderedComponent<HueBridgeEditComponent> RenderForm(HueBridge bridge) =>
        Render<HueBridgeEditComponent>(parameters => parameters.Add(component => component.Subject, bridge));

    /// <summary>Records the app key the bridge holds each time the property is written, by default its host address.</summary>
    private sealed class AppKeyAtHostAddressWriteRecorder(string propertyName = nameof(HueBridge.HostAddress)) : IWriteInterceptor
    {
        public List<string?> AppKeys { get; } = [];

        public void WriteProperty<TProperty>(ref PropertyWriteContext<TProperty> context, WriteInterceptionDelegate<TProperty> next)
        {
            next(ref context);
            if (context.Property is { Subject: HueBridge bridge, Name: var name } && name == propertyName)
            {
                AppKeys.Add(bridge.AppKey);
            }
        }
    }
}
