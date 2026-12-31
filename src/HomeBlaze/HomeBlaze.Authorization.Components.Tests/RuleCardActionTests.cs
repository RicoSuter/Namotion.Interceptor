using Bunit;
using MudBlazor;
using MudBlazor.Extensions;
using Namotion.Interceptor.Authorization;
using Xunit;

namespace HomeBlaze.Authorization.Components.Tests;

public sealed class RuleCardActionTests : RoleEditorTestContext
{
    private PermissionRule? _changedRule;

    [Fact]
    public void WhenARuleAllowsHistory_ThenTheActionsAreOfferedAndOnlyHistoryIsChecked()
    {
        // Arrange
        var rule = new PermissionRule { Paths = ["Devices/**"], Actions = [AuthorizationActions.History] };

        // Act
        var component = RenderCard(rule);

        // Assert
        Assert.Equal(
            [.. MemberTags.OptOut, .. MemberTags.OptIn.Select(tag => $"{tag} (opt-in)"), "read", "write", "execute", "history"],
            component.FindComponents<MudCheckBox<bool>>().Select(box => box.Instance.Label ?? string.Empty).ToArray());
        Assert.True(GetCheckBox(component, AuthorizationActions.History).Instance.GetState(box => box.Value));
        Assert.False(GetCheckBox(component, PermissionAction.Read).Instance.GetState(box => box.Value));
    }

    [Fact]
    public async Task WhenTheHistoryCheckboxIsToggled_ThenTheRuleGainsAndLosesTheAction()
    {
        // Arrange
        var component = RenderCard(new PermissionRule { Paths = ["Devices/**"], Actions = [PermissionAction.Read] });
        var history = GetCheckBox(component, AuthorizationActions.History);

        // Act
        await component.InvokeAsync(() => history.Instance.ValueChanged.InvokeAsync(true));

        // Assert
        Assert.Equal([PermissionAction.Read, AuthorizationActions.History], _changedRule!.Actions.ToArray());
        Assert.Equal(["Devices/**"], _changedRule.Paths.ToArray());

        // Act
        await component.InvokeAsync(() => GetCheckBox(component, AuthorizationActions.History).Instance.ValueChanged.InvokeAsync(false));

        // Assert
        Assert.Equal([PermissionAction.Read], _changedRule.Actions.ToArray());
    }

    private IRenderedComponent<RuleCard> RenderCard(PermissionRule rule) =>
        Render<RuleCard>(parameters => parameters
            .Add(card => card.Rule, rule)
            .Add(card => card.RuleChanged, (PermissionRule changed) => _changedRule = changed));

    private static IRenderedComponent<MudCheckBox<bool>> GetCheckBox(IRenderedComponent<RuleCard> component, PermissionAction action) =>
        component.FindComponents<MudCheckBox<bool>>().Single(box => box.Instance.Label == action.Name);
}
