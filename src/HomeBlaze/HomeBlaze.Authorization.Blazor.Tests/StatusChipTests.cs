using Bunit;
using MudBlazor;
using Xunit;

namespace HomeBlaze.Authorization.Blazor.Tests;

public class StatusChipTests : RoleEditorTestContext
{
    [Fact]
    public void WhenTheChipHasATooltipAndARemoveCallback_ThenItShowsBothAndRemoves()
    {
        // Arrange
        var removed = false;
        var chip = Render<StatusChip>(parameters => parameters
            .Add(c => c.Text, "reader")
            .Add(c => c.Tooltip, "Role 'reader' is not defined.")
            .Add(c => c.Color, Color.Error)
            .Add(c => c.TestId, "role-reader")
            .Add(c => c.OnRemove, () => removed = true));

        // Act
        chip.Find("[aria-label='Remove reader']").Click();

        // Assert
        Assert.True(removed);
        Assert.NotNull(chip.Find("[data-testid='role-reader']"));
    }

    [Fact]
    public void WhenTheChipHasNoRemoveCallback_ThenItHasNoRemoveButton()
    {
        // Act
        var chip = Render<StatusChip>(parameters => parameters.Add(c => c.Text, "state"));

        // Assert
        Assert.Empty(chip.FindAll(".mud-chip-close-button"));
    }
}
