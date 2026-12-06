using Bunit;
using MudBlazor;
using MudBlazor.Services;
using Xunit;

namespace HomeBlaze.Authorization.Blazor.Tests;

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
    public void WhenTheChipHasAnErrorAndARemoveCallback_ThenItShowsBothAndRemoves()
    {
        // Arrange
        var removed = false;
        var chip = Render<StatusChip>(parameters => parameters
            .Add(parameter => parameter.Text, "reader")
            .Add(parameter => parameter.Error, "Role 'reader' is not defined.")
            .Add(parameter => parameter.TestId, "role-reader")
            .Add(parameter => parameter.OnRemove, () => removed = true));

        // Act
        chip.Find("[data-testid='role-reader'] [aria-label='Remove reader']").Click();

        // Assert
        Assert.True(removed);
        Assert.Contains("mud-chip-color-error", chip.Find("[data-testid='role-reader']").ClassName);
        Assert.Equal("Role 'reader' is not defined.", chip.FindComponent<MudTooltip>().Instance.Text);
    }
}
