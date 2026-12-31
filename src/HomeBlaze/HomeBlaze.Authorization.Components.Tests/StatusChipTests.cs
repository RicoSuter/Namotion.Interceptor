using Bunit;
using Microsoft.AspNetCore.Components.Web;
using MudBlazor;
using MudBlazor.Services;
using Xunit;

namespace HomeBlaze.Authorization.Components.Tests;

public sealed class StatusChipTests : BunitContext, IAsyncLifetime
{
    public StatusChipTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddMudServices();
    }

    public Task InitializeAsync() => Task.CompletedTask;

    // MudBlazor's services only dispose asynchronously, which xUnit 2 calls through IAsyncLifetime alone.
    Task IAsyncLifetime.DisposeAsync() => DisposeAsync().AsTask();

    [Fact]
    public async Task WhenTheChipHasAnErrorAndARemoveCallback_ThenItShowsBothAndRemoves()
    {
        // Arrange
        var removed = false;
        var chip = Render<StatusChip>(parameters => parameters
            .Add(parameter => parameter.Text, "reader")
            .Add(parameter => parameter.Error, "Role 'reader' is not defined.")
            .Add(parameter => parameter.TestId, "role-reader")
            .Add(parameter => parameter.OnRemove, () => removed = true));

        // Act
        // Click does not wait for the handler: the batch timer of the MudBlazor popover service ticks on the
        // dispatcher, and a click queued behind a tick runs after the assertions.
        await chip.Find("[data-testid='role-reader'] [aria-label='Remove reader']").ClickAsync(new MouseEventArgs());

        // Assert
        Assert.True(removed);
        Assert.Contains("mud-chip-color-error", chip.Find("[data-testid='role-reader']").ClassName);
        Assert.Equal("Role 'reader' is not defined.", chip.FindComponent<MudTooltip>().Instance.Text);
    }
}
