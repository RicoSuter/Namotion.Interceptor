using Bunit;
using HomeBlaze.Abstractions.Metadata;
using HomeBlaze.Components.Dialogs;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Extensions;
using MudBlazor.Services;
using Xunit;

namespace HomeBlaze.Components.Tests;

/// <summary>The inputs of the parameter dialog: the mark of a required one, and when they show that a value is missing or invalid.</summary>
public sealed class MethodParameterDialogInputTests : BunitContext, IAsyncLifetime
{
    public MethodParameterDialogInputTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddMudServices(options => options.PopoverOptions.CheckForPopoverProvider = false);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    // MudBlazor's services only dispose asynchronously, which xUnit 2 calls through IAsyncLifetime alone.
    Task IAsyncLifetime.DisposeAsync() => DisposeAsync().AsTask();

    [Fact]
    public async Task WhenARequiredFieldIsUntouched_ThenItShowsNoErrorAndExecuteIsDisabled()
    {
        // Arrange & Act
        var provider = await ShowAsync();

        // Assert
        Assert.All(provider.FindComponents<MudTextField<string>>(), field => Assert.False(field.Instance.GetState(input => input.Error)));
        Assert.DoesNotContain("This field is required", provider.Markup, StringComparison.Ordinal);
        Assert.True(FindExecute(provider).HasAttribute("disabled"));
    }

    [Fact]
    public async Task WhenARequiredFieldIsEmptiedAgain_ThenItShowsTheErrorAndExecuteIsDisabled()
    {
        // Arrange
        var provider = await ShowAsync();
        var userName = provider.FindComponents<MudTextField<string>>()[0];

        // Act
        await userName.InvokeAsync(() => userName.Instance.ValueChanged.InvokeAsync("ada"));
        var isEnabledWithValue = !FindExecute(provider).HasAttribute("disabled");
        await userName.InvokeAsync(() => userName.Instance.ValueChanged.InvokeAsync(""));

        // Assert
        Assert.True(isEnabledWithValue);
        Assert.Equal("This field is required", userName.Instance.GetState(field => field.ErrorText));
        Assert.True(userName.Instance.GetState(field => field.Error));
        Assert.True(FindExecute(provider).HasAttribute("disabled"));
    }

    [Fact]
    public async Task WhenAFieldIsRequired_ThenItsLabelIsMarkedOnce()
    {
        // Arrange & Act
        var provider = await ShowAsync();

        // Assert: MudBlazor adds the mark of a required input itself.
        var userName = provider.FindComponents<MudTextField<string>>()[0].Instance;
        Assert.Equal("UserName", userName.Label);
        Assert.True(userName.Required);
    }

    private static AngleSharp.Dom.IElement FindExecute(IRenderedComponent<MudDialogProvider> provider) =>
        provider.FindAll("button").Single(button => button.TextContent.Trim() == "Execute");

    private async Task<IRenderedComponent<MudDialogProvider>> ShowAsync()
    {
        var method = new MethodMetadata(_ => null)
        {
            Kind = MethodKind.Operation,
            Title = "Add User",
            Parameters =
            [
                new MethodParameter { Name = "userName", Type = typeof(string) },
                new MethodParameter { Name = "email", Type = typeof(string), IsNullable = true }
            ]
        };

        var provider = Render<MudDialogProvider>();
        var dialogService = Services.GetRequiredService<IDialogService>();
        await provider.InvokeAsync(() => MethodParameterDialog.ShowAsync(dialogService, method));
        return provider;
    }
}
