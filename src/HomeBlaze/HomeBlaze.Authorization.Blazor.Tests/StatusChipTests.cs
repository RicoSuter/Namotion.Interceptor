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
        chip.Find("[data-testid='role-reader'] [aria-label='Remove reader']").Click();

        // Assert
        Assert.True(removed);
        Assert.Equal("Role 'reader' is not defined.", chip.FindComponent<MudTooltip>().Instance.Text);
    }
}
