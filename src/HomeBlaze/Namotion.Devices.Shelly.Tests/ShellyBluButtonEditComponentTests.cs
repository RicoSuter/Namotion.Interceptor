using Bunit;
using HomeBlaze.Components.Tests.Access;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MudBlazor;
using Namotion.Devices.Shelly.HomeBlaze;
using Namotion.Interceptor;
using Xunit;

namespace Namotion.Devices.Shelly.Tests;

public sealed class ShellyBluButtonEditComponentTests : WidgetAccessTestBase
{
    private const string StoredKey = "00112233445566778899aabbccddeeff";

    public ShellyBluButtonEditComponentTests()
    {
        Services.AddSingleton<IInterceptorSubjectContext>(InterceptorSubjectContext.Create());
        Services.AddSingleton(TimeProvider.System);
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [Fact]
    public async Task WhenTheMacAddressChanges_ThenSavingRemovesTheStoredKey()
    {
        // Arrange
        var button = CreateButton();
        var rendered = RenderForm(button);

        // Act
        await ChangeMacAddressAsync(rendered, "7C:C6:B6:65:43:21");
        var markup = rendered.Markup;
        await rendered.InvokeAsync(() => rendered.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.Contains("the MAC address has changed", markup, StringComparison.Ordinal);
        Assert.DoesNotContain("Remove the stored encryption key", markup, StringComparison.Ordinal);
        Assert.Equal("7C:C6:B6:65:43:21", button.MacAddress);
        Assert.Null(button.EncryptionKey);
    }

    [Fact]
    public async Task WhenTheMacAddressIsOnlyWrittenDifferently_ThenSavingKeepsTheStoredKey()
    {
        // Arrange
        var button = CreateButton();
        var rendered = RenderForm(button);

        // Act
        await ChangeMacAddressAsync(rendered, "7cc6b6123456");
        var markup = rendered.Markup;
        await rendered.InvokeAsync(() => rendered.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.Contains("Remove the stored encryption key", markup, StringComparison.Ordinal);
        Assert.Equal("7cc6b6123456", button.MacAddress);
        Assert.Equal(StoredKey, button.EncryptionKey);
    }

    private static ShellyBluButton CreateButton() =>
        new(TimeProvider.System, NullLogger<ShellyBluButton>.Instance) { MacAddress = "7C:C6:B6:12:34:56", EncryptionKey = StoredKey };

    private IRenderedComponent<ShellyBluButtonEditComponent> RenderForm(ShellyBluButton button) =>
        Render<ShellyBluButtonEditComponent>(parameters => parameters.Add(component => component.Subject, button));

    private static Task ChangeMacAddressAsync(IRenderedComponent<ShellyBluButtonEditComponent> rendered, string macAddress)
    {
        var autocomplete = rendered.FindComponent<MudAutocomplete<string>>();
        return rendered.InvokeAsync(() => autocomplete.Instance.ValueChanged.InvokeAsync(macAddress));
    }
}
