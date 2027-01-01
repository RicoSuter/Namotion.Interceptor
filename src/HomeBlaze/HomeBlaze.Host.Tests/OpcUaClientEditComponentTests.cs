using Bunit;
using HomeBlaze.OpcUa;
using HomeBlaze.OpcUa.Components;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging.Abstractions;
using MudBlazor.Services;

namespace HomeBlaze.Host.Tests;

/// <summary>The edit dialog of an OPC UA client keeps the stored password only for the server it was stored with.</summary>
public sealed class OpcUaClientEditComponentTests : BunitContext, IAsyncLifetime
{
    public OpcUaClientEditComponentTests()
    {
        Services.AddMudServices(options => options.PopoverOptions.CheckForPopoverProvider = false);
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    public Task InitializeAsync() => Task.CompletedTask;

    // MudBlazor's services only dispose asynchronously, which xUnit 2 calls through IAsyncLifetime alone.
    async Task IAsyncLifetime.DisposeAsync() => await DisposeAsync();

    [Fact]
    public async Task WhenTheServerUrlIsUnchanged_ThenTheFormDoesNotShowThePasswordAndSavingKeepsIt()
    {
        // Arrange
        var client = CreateClient();
        var rendered = Render<OpcUaClientEditComponent>(parameters => parameters.Add(component => component.Subject, client));

        // Act
        await rendered.FindAll("input[type=text]")[0].InputAsync(new ChangeEventArgs { Value = "Plant" });
        await rendered.InvokeAsync(() => rendered.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.DoesNotContain("stored-secret", rendered.Markup, StringComparison.Ordinal);
        Assert.Equal("Plant", client.Name);
        Assert.Equal("stored-secret", client.Password);
    }

    [Fact]
    public async Task WhenTheServerUrlChanges_ThenSavingRemovesTheStoredPassword()
    {
        // Arrange
        var client = CreateClient();
        var rendered = Render<OpcUaClientEditComponent>(parameters => parameters.Add(component => component.Subject, client));

        // Act
        await rendered.FindAll("input[type=text]")[1].InputAsync(new ChangeEventArgs { Value = "opc.tcp://other:4840" });
        var markupBeforeSave = rendered.Markup;
        await rendered.InvokeAsync(() => rendered.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.Contains("the server URL has changed, so saving removes the current password", markupBeforeSave, StringComparison.Ordinal);
        Assert.Equal("opc.tcp://other:4840", client.ServerUrl);
        Assert.Null(client.Password);
    }

    [Fact]
    public async Task WhenTheStoredPasswordIsRemoved_ThenSavingRemovesItAndTheFieldIsDisabled()
    {
        // Arrange
        var client = CreateClient();
        var rendered = Render<OpcUaClientEditComponent>(parameters => parameters.Add(component => component.Subject, client));

        // Act
        await rendered.Find(".mud-switch input").ChangeAsync(new ChangeEventArgs { Value = true });
        var isPasswordDisabled = rendered.Find("input[type=password]").HasAttribute("disabled");
        await rendered.InvokeAsync(() => rendered.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.True(isPasswordDisabled);
        Assert.Null(client.Password);
        Assert.Equal("operator", client.Username);
    }

    [Fact]
    public async Task WhenAPasswordIsTyped_ThenSavingReplacesTheStoredOne()
    {
        // Arrange
        var client = CreateClient();
        var rendered = Render<OpcUaClientEditComponent>(parameters => parameters.Add(component => component.Subject, client));

        // Act
        await rendered.Find("input[type=password]").InputAsync(new ChangeEventArgs { Value = "new-secret" });
        await rendered.InvokeAsync(() => rendered.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.Equal("new-secret", client.Password);
    }

    private static OpcUaClient CreateClient() => new(NullLogger<OpcUaClient>.Instance)
    {
        Name = "Line",
        ServerUrl = "opc.tcp://plant:4840",
        Username = "operator",
        Password = "stored-secret"
    };
}
