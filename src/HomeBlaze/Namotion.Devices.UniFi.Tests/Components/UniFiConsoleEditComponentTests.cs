using Bunit;
using HomeBlaze.Components.Tests.Access;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.UniFi.HomeBlaze;
using Namotion.Interceptor;
using Namotion.Interceptor.Interceptors;
using Xunit;

namespace Namotion.Devices.UniFi.Tests.Components;

public sealed class UniFiConsoleEditComponentTests : WidgetAccessTestBase
{
    public UniFiConsoleEditComponentTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [Fact]
    public async Task WhenTheHostAddressChanges_ThenSavingRemovesTheStoredApiKey()
    {
        // Arrange
        var console = Attach(CreateConsole("stored-key"));
        var recorder = new ApiKeyAtHostAddressWriteRecorder();
        ((IInterceptorSubject)console).Context.AddService<IWriteInterceptor>(recorder);
        var rendered = RenderForm(console);

        // Act
        await rendered.FindAll("input[type=text]")[1].InputAsync(new ChangeEventArgs { Value = "192.0.2.2" });
        var isValidWithoutKey = rendered.Instance.IsValid;
        var markupWithoutKey = rendered.Markup;
        await rendered.Find("input[type=password]").InputAsync(new ChangeEventArgs { Value = "new-key" });
        var isValidWithKey = rendered.Instance.IsValid;
        await rendered.InvokeAsync(() => rendered.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.False(isValidWithoutKey);
        Assert.Contains("the host address has changed", markupWithoutKey, StringComparison.Ordinal);
        Assert.DoesNotContain("leave empty to keep the current one", markupWithoutKey, StringComparison.Ordinal);
        Assert.True(isValidWithKey);
        Assert.Equal([null], recorder.ApiKeys);
        Assert.Equal("192.0.2.2", console.HostAddress);
        Assert.Equal("new-key", console.ApiKey);
    }

    [Fact]
    public async Task WhenTheHostAddressChangesWhileTheDialogIsOpen_ThenANewApiKeyIsSavedOnlyWithTheShownHost()
    {
        // Arrange
        var console = Attach(CreateConsole("stored-key"));
        var rendered = RenderForm(console);
        console.HostAddress = "192.0.2.9";
        var recorder = new ApiKeyAtHostAddressWriteRecorder();
        ((IInterceptorSubject)console).Context.AddService<IWriteInterceptor>(recorder);

        // Act
        var isValidWithoutKey = rendered.Instance.IsValid;
        await rendered.Find("input[type=password]").InputAsync(new ChangeEventArgs { Value = "new-key" });
        await rendered.InvokeAsync(() => rendered.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.False(isValidWithoutKey);
        Assert.Equal([null], recorder.ApiKeys);
        Assert.Equal("192.0.2.1", console.HostAddress);
        Assert.Equal("new-key", console.ApiKey);
    }

    [Fact]
    public async Task WhenTheHostIsUnchanged_ThenSavingKeepsTheApiKey()
    {
        // Arrange
        var console = Attach(CreateConsole("stored-key"));
        var rendered = RenderForm(console);

        // Act
        await rendered.FindAll("input[type=text]")[0].InputAsync(new ChangeEventArgs { Value = "Office" });
        var isValid = rendered.Instance.IsValid;
        await rendered.InvokeAsync(() => rendered.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.True(isValid);
        Assert.Contains("leave empty to keep the current one", rendered.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("stored-key", rendered.Markup, StringComparison.Ordinal);
        Assert.Equal("Office", console.Name);
        Assert.Equal("192.0.2.1", console.HostAddress);
        Assert.Equal("stored-key", console.ApiKey);
    }

    [Fact]
    public async Task WhenTheConsoleHasNoApiKey_ThenOneIsRequired()
    {
        // Arrange
        var console = Attach(CreateConsole(apiKey: null));
        var rendered = RenderForm(console);
        var isValidWithoutKey = rendered.Instance.IsValid;

        // Act
        await rendered.Find("input[type=password]").InputAsync(new ChangeEventArgs { Value = "new-key" });
        var isValidWithKey = rendered.Instance.IsValid;
        await rendered.InvokeAsync(() => rendered.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.False(isValidWithoutKey);
        Assert.True(isValidWithKey);
        Assert.Equal("new-key", console.ApiKey);
    }

    [Fact]
    public void WhenDevicesAndClientsAreHidden_ThenTheEditComponentDoesNotCountThem()
    {
        // Arrange
        var console = Attach(CreateConsole("stored-key"));
        console.Devices = new Dictionary<string, UniFiDevice>(StringComparer.Ordinal)
        {
            ["shown"] = new("02:00:00:00:00:01") { IsConnected = true },
            ["hidden"] = new("02:00:00:00:00:02") { IsConnected = true }
        };
        console.Clients = new Dictionary<string, UniFiClient>(StringComparer.Ordinal)
        {
            ["present"] = new("02:00:00:00:01:01") { IsPresent = true },
            ["absent"] = new("02:00:00:00:01:02") { IsPresent = false },
            ["unreadable"] = new("02:00:00:00:01:03") { IsPresent = true },
            ["hidden"] = new("02:00:00:00:01:04") { IsPresent = true }
        };
        Permissions.NotVisible.Add(console.Devices["hidden"]);
        Permissions.NotVisible.Add(console.Clients["hidden"]);
        Permissions.CannotRead.Add(Member(console.Clients["unreadable"], nameof(UniFiClient.IsPresent)));

        // Act
        var rendered = RenderForm(console);

        // Assert
        Assert.Contains("Devices: 1 connected of 1", rendered.Markup, StringComparison.Ordinal);
        Assert.Contains("Clients: 1 present of 3", rendered.Markup, StringComparison.Ordinal);
    }

    private static UniFiConsole CreateConsole(string? apiKey) =>
        new(NullLogger<UniFiConsole>.Instance) { HostAddress = "192.0.2.1", ApiKey = apiKey };

    private IRenderedComponent<UniFiConsoleEditComponent> RenderForm(UniFiConsole console) =>
        Render<UniFiConsoleEditComponent>(parameters => parameters.Add(component => component.Subject, console));

    /// <summary>Records the API key the console holds each time its host address is written.</summary>
    private sealed class ApiKeyAtHostAddressWriteRecorder : IWriteInterceptor
    {
        public List<string?> ApiKeys { get; } = [];

        public void WriteProperty<TProperty>(ref PropertyWriteContext<TProperty> context, WriteInterceptionDelegate<TProperty> next)
        {
            next(ref context);
            if (context.Property is { Subject: UniFiConsole console, Name: nameof(UniFiConsole.HostAddress) })
            {
                ApiKeys.Add(console.ApiKey);
            }
        }
    }
}
