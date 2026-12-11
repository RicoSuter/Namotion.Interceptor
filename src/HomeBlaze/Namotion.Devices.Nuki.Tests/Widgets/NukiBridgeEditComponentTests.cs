using Bunit;
using HomeBlaze.Components.Tests.Access;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.Nuki.HomeBlaze;
using Namotion.Interceptor;
using Namotion.Interceptor.Interceptors;
using Xunit;

namespace Namotion.Devices.Nuki.Tests.Widgets;

public sealed class NukiBridgeEditComponentTests : WidgetAccessTestBase
{
    private readonly NukiBridge _bridge = new(NullLogger<NukiBridge>.Instance) { HostAddress = "192.0.2.50:8080", Token = "stored-token" };

    public NukiBridgeEditComponentTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [Fact]
    public async Task WhenTheHostAddressChanges_ThenSavingRemovesTheStoredTokenBeforeItWritesTheHost()
    {
        // Arrange
        Attach(_bridge);
        var recorder = new TokenAtHostAddressWriteRecorder();
        ((IInterceptorSubject)_bridge).Context.AddService<IWriteInterceptor>(recorder);
        var rendered = RenderForm();

        // Act
        await rendered.FindAll("input[type=text]")[0].InputAsync(new ChangeEventArgs { Value = "192.0.2.51:8080" });
        var isValidWithoutToken = rendered.Instance.IsValid;
        await rendered.Find("input[type=password]").InputAsync(new ChangeEventArgs { Value = "new-token" });
        await rendered.InvokeAsync(() => rendered.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.False(isValidWithoutToken);
        Assert.Equal([null], recorder.Tokens);
        Assert.Equal("192.0.2.51:8080", _bridge.HostAddress);
        Assert.Equal("new-token", _bridge.Token);
    }

    [Fact]
    public async Task WhenTheHostAddressChangesWhileTheDialogIsOpen_ThenANewTokenIsSavedOnlyWithTheShownHost()
    {
        // Arrange
        Attach(_bridge);
        var rendered = RenderForm();
        _bridge.HostAddress = "192.0.2.59:8080";
        var recorder = new TokenAtHostAddressWriteRecorder();
        ((IInterceptorSubject)_bridge).Context.AddService<IWriteInterceptor>(recorder);

        // Act
        var isValidWithoutToken = rendered.Instance.IsValid;
        await rendered.Find("input[type=password]").InputAsync(new ChangeEventArgs { Value = "new-token" });
        await rendered.InvokeAsync(() => rendered.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.False(isValidWithoutToken);
        Assert.Equal([null], recorder.Tokens);
        Assert.Equal("192.0.2.50:8080", _bridge.HostAddress);
        Assert.Equal("new-token", _bridge.Token);
    }

    [Fact]
    public async Task WhenTheHostIsUnchanged_ThenSavingKeepsTheToken()
    {
        // Arrange
        Attach(_bridge);
        var rendered = RenderForm();

        // Act
        var isValid = rendered.Instance.IsValid;
        await rendered.InvokeAsync(() => rendered.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.True(isValid);
        Assert.DoesNotContain("stored-token", rendered.Markup, StringComparison.Ordinal);
        Assert.Equal("192.0.2.50:8080", _bridge.HostAddress);
        Assert.Equal("stored-token", _bridge.Token);
    }

    protected override ValueTask DisposeFixturesAsync()
    {
        _bridge.Dispose();
        return ValueTask.CompletedTask;
    }

    private IRenderedComponent<NukiBridgeEditComponent> RenderForm() =>
        Render<NukiBridgeEditComponent>(parameters => parameters.Add(component => component.Subject, _bridge));

    /// <summary>Records the token the bridge holds each time its host address is written.</summary>
    private sealed class TokenAtHostAddressWriteRecorder : IWriteInterceptor
    {
        public List<string?> Tokens { get; } = [];

        public void WriteProperty<TProperty>(ref PropertyWriteContext<TProperty> context, WriteInterceptionDelegate<TProperty> next)
        {
            next(ref context);
            if (context.Property is { Subject: NukiBridge bridge, Name: nameof(NukiBridge.HostAddress) })
            {
                Tokens.Add(bridge.Token);
            }
        }
    }
}
