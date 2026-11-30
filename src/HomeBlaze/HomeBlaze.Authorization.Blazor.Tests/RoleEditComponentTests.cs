using Bunit;
using HomeBlaze.Authorization.Tests;
using Microsoft.AspNetCore.Components.Web;
using MudBlazor;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Testing;
using Xunit;

namespace HomeBlaze.Authorization.Blazor.Tests;

public sealed class RoleEditComponentTests : RoleEditorTestContext
{
    private const string ChangedMessage =
        "The role was changed, renamed or deleted, or its file was reloaded, since it was opened. Open it again and repeat the change.";

    [Fact]
    public void WhenTheRoleIsLoaded_ThenItsIncludesAndRulesAreShownWithoutANameLine()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Includes = ["reader"];
        role.Allow = [new PermissionRule { Paths = ["/Devices/**"], Actions = [PermissionAction.Read, AuthorizationActions.Execute] }];
        role.Deny = [new PermissionRule { Tags = [MemberTags.Secret], Actions = [PermissionAction.Read] }];

        // Act
        var component = RenderEditor(role);

        // Assert
        var usedBy = component.Find(".role-edit").FirstElementChild;
        Assert.Equal("role-edit-used-by", usedBy?.GetAttribute("data-testid"));
        Assert.Contains("role-edit-tabs", usedBy?.NextElementSibling?.ClassName);
        Assert.Equal(BuiltInRoles.ReaderName, component.Find("[data-testid='role-edit-include-reader']").TextContent.Trim());

        var allowCard = Assert.Single(GetCards(component, "allow"));
        Assert.Equal(["/Devices/**"], GetChips(allowCard, "rule-paths"));
        Assert.Equal("any", allowCard.QuerySelector("[data-testid='rule-types-any']")?.TextContent.Trim());
        Assert.Equal([true, false, true, false], GetActionStates(component, 0));

        var denyCard = Assert.Single(GetCards(component, "deny"));
        Assert.Equal([MemberTags.Secret], GetChips(denyCard, "rule-tags"));
        Assert.True(component.Instance.IsValid);
        Assert.False(component.Instance.IsDirty);
    }

    [Fact]
    public void WhenTheRoleIsLoaded_ThenTheBuiltInRolesAndTheSystemRulesAreDescribedWithTheIncludes()
    {
        // Act
        var component = RenderEditor(Graph.GetRole("kitchen"));

        // Assert
        Assert.Contains("The system rules apply to every role.", component.Find("[data-testid='role-edit-builtin-roles']").TextContent);
        Assert.Equal("reader: Reads every member and its history and executes queries.",
            component.Find("[data-testid='role-edit-builtin-role-reader']").TextContent.Trim());
        Assert.Equal("operator: Includes reader, writes every member and executes operations.",
            component.Find("[data-testid='role-edit-builtin-role-operator']").TextContent.Trim());
        Assert.Equal("everything: Allows every action on every member.",
            component.Find("[data-testid='role-edit-builtin-role-everything']").TextContent.Trim());
    }

    [Fact]
    public void WhenTheRoleIsLoaded_ThenTheTabsAreRolesAllowAndDenyWithTheirCountsAndPreview()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Allow =
        [
            new PermissionRule { Actions = [PermissionAction.Read] },
            new PermissionRule { Actions = [PermissionAction.Write] }
        ];
        role.Deny = [new PermissionRule { Actions = [PermissionAction.Read] }];

        // Act
        var component = RenderEditor(role);

        // Assert
        Assert.Equal("Roles", component.Find("[data-testid='role-edit-tab-roles']").TextContent.Trim());
        Assert.Equal("Allow (2)", component.Find("[data-testid='role-edit-tab-allow']").TextContent.Trim());
        Assert.Equal("Deny (1)", component.Find("[data-testid='role-edit-tab-deny']").TextContent.Trim());
        Assert.Equal("Preview", component.Find("[data-testid='role-edit-tab-preview']").TextContent.Trim());
        Assert.Empty(component.FindAll("[data-testid='role-edit-tab-allow-error']"));
        Assert.Empty(component.FindAll("[data-testid='role-edit-tab-deny-error']"));
    }

    [Fact]
    public void WhenAnIncludedRoleCannotBeUsed_ThenOnlyTheRolesTabShowsTheErrorMarker()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Includes = [BuiltInRoles.ReaderName, "ghost"];

        // Act
        var component = RenderEditor(role);

        // Assert
        var marker = component.Find("[data-testid='role-edit-tab-roles-error']");
        Assert.Equal("Includes a role that cannot be used", marker.GetAttribute("aria-label"));
        Assert.Empty(component.FindAll("[data-testid='role-edit-tab-allow-error']"));
        Assert.Empty(component.FindAll("[data-testid='role-edit-tab-deny-error']"));
    }

    [Fact]
    public async Task WhenAMissingIncludedRoleIsAddedWhileTheDialogIsOpen_ThenTheRolesTabMarkerAndTheErrorChipGo()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Includes = ["pantry"];
        var component = RenderEditor(role);

        // Act
        Graph.Authorization.Roles = new Dictionary<string, Role>(Graph.Authorization.Roles) { ["pantry"] = new Role() };

        // Assert
        await component.WaitForAssertionAsync(
            () => Assert.Empty(component.FindAll("[data-testid='role-edit-tab-roles-error']")),
            TestTimeouts.Default);
        Assert.DoesNotContain("mud-chip-color-error", component.Find("[data-testid='role-edit-include-pantry']").ClassName);
    }

    [Fact]
    public async Task WhenARuleBecomesInvalid_ThenOnlyTheTabOfItsListShowsTheErrorMarker()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Allow = [new PermissionRule { Actions = [PermissionAction.Read] }];
        var component = RenderEditor(role);

        // Act
        await SetActionAsync(component, 0, "read", false);

        // Assert
        Assert.Single(component.FindAll("[data-testid='role-edit-tab-allow-error']"));
        Assert.Empty(component.FindAll("[data-testid='role-edit-tab-deny-error']"));
    }

    [Fact]
    public void WhenAListHasNoRules_ThenItsTabSaysSo()
    {
        // Act
        var component = RenderEditor(Graph.GetRole("kitchen"));

        // Assert
        Assert.Equal("No allow rules yet", component.Find("[data-testid='role-edit-allow-empty']").TextContent.Trim());
        Assert.Equal("No deny rules yet", component.Find("[data-testid='role-edit-deny-empty']").TextContent.Trim());
    }

    [Fact]
    public async Task WhenARuleIsAddedToAnEmptyList_ThenOnlyItsTabNoLongerSaysItHasNoRules()
    {
        // Arrange
        var component = RenderEditor(Graph.GetRole("kitchen"));

        // Act
        await component.Find("[data-testid='role-edit-add-allow']").ClickAsync(new MouseEventArgs());

        // Assert
        Assert.Empty(component.FindAll("[data-testid='role-edit-allow-empty']"));
        Assert.Single(component.FindAll("[data-testid='role-edit-deny-empty']"));
        Assert.Equal("Allow (1)", component.Find("[data-testid='role-edit-tab-allow']").TextContent.Trim());
        Assert.Single(component.FindAll("[data-testid='role-edit-tab-allow-error']"));
        Assert.Empty(component.FindAll("[data-testid='role-edit-tab-deny-error']"));
    }

    [Fact]
    public async Task WhenARuleIsAdded_ThenItHasNoActionAndTheRoleIsInvalidUntilOneIsChecked()
    {
        // Arrange
        var component = RenderEditor(Graph.GetRole("kitchen"));
        var validity = new List<bool>();
        component.Instance.IsValidChanged += validity.Add;

        // Act
        await component.Find("[data-testid='role-edit-add-deny']").ClickAsync(new MouseEventArgs());

        // Assert
        Assert.Single(GetCards(component, "deny"));
        Assert.Empty(GetCards(component, "allow"));
        Assert.False(component.Instance.IsValid);
        Assert.True(component.Instance.IsDirty);
        Assert.Contains("Select at least one action.", component.Markup);

        // Act
        await SetActionAsync(component, 0, "write", true);

        // Assert
        Assert.True(component.Instance.IsValid);
        Assert.Equal([false, true], validity);
    }

    [Fact]
    public async Task WhenTheOnlyActionOfARuleIsUnchecked_ThenTheRoleIsInvalid()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Allow = [new PermissionRule { Actions = [PermissionAction.Read] }];
        var component = RenderEditor(role);

        // Act
        await SetActionAsync(component, 0, "read", false);

        // Assert
        Assert.False(component.Instance.IsValid);
        Assert.Contains("Select at least one action.", component.Markup);
    }

    [Fact]
    public async Task WhenARuleIsRemoved_ThenItsCardIsGoneAndTheOthersKeepTheirRules()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Allow =
        [
            new PermissionRule { Paths = ["/First"], Actions = [PermissionAction.Read] },
            new PermissionRule { Paths = ["/Second"], Actions = [PermissionAction.Read] }
        ];
        var component = RenderEditor(role);

        // Act
        await GetCards(component, "allow")[0].QuerySelector("[data-testid='rule-remove']")!.ClickAsync(new MouseEventArgs());

        // Assert
        var card = Assert.Single(GetCards(component, "allow"));
        Assert.Equal(["/Second"], GetChips(card, "rule-paths"));
        Assert.True(component.Instance.IsDirty);
    }

    [Fact]
    public async Task WhenSaved_ThenANewRoleWithTheEditedRulesReplacesTheRoleAndTheHostSavesTheAuthorization()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Includes = [BuiltInRoles.ReaderName];
        role.Allow = [new PermissionRule { Paths = ["/Devices/**"], Actions = [PermissionAction.Read] }];
        var component = RenderEditor(role);
        await component.Find("[data-testid='role-edit-add-deny']").ClickAsync(new MouseEventArgs());
        await SetActionAsync(component, 1, "write", true);
        await EnterTextAsync(component, "role-edit-deny-rule-0", "rule-members", "Secret*");

        // Act
        await component.InvokeAsync(() => component.Instance.SaveAsync(CancellationToken.None));

        // Assert
        var savedRole = Graph.GetRole("kitchen");
        Assert.NotSame(role, savedRole);
        Assert.Equal([BuiltInRoles.ReaderName], savedRole.Includes);
        Assert.Equal([new PermissionRule { Paths = ["/Devices/**"], Actions = [PermissionAction.Read] }], savedRole.Allow);
        Assert.Equal([new PermissionRule { Members = ["Secret*"], Actions = [PermissionAction.Write] }], savedRole.Deny);
        Assert.Empty(role.Deny);
        Assert.Same(Graph.Authorization, component.Instance.SavedSubject);
        Assert.False(component.Instance.IsDirty);
    }

    [Fact]
    public async Task WhenTheRoleIsInvalid_ThenSavingThrowsAndChangesNothing()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        var component = RenderEditor(role);
        await component.Find("[data-testid='role-edit-add-allow']").ClickAsync(new MouseEventArgs());

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => component.InvokeAsync(() => component.Instance.SaveAsync(CancellationToken.None)));
        Assert.Same(role, Graph.GetRole("kitchen"));
    }

    [Fact]
    public async Task WhenIncludesAreOffered_ThenTheRoleItselfIsNot()
    {
        // Arrange
        var component = RenderEditor(Graph.GetRole("kitchen"));
        var select = component.FindComponent<RoleSelector>().FindComponent<MudSelect<string>>();

        // Act
        await component.InvokeAsync(select.Instance.OpenMenu);

        // Assert
        var options = PopoverProvider.FindComponents<MudSelectItem<string>>().Select(item => item.Instance.Value).ToList();
        Assert.Equal([BuiltInRoles.ReaderName, BuiltInRoles.OperatorName, BuiltInRoles.EverythingName, "garden"], options);
    }

    [Fact]
    public async Task WhenAnIncludeIsSelected_ThenTheEditedRoleHasItAndIsDirty()
    {
        // Arrange
        var component = RenderEditor(Graph.GetRole("kitchen"));
        var select = component.FindComponent<RoleSelector>().FindComponent<MudSelect<string>>();

        // Act
        await component.InvokeAsync(() => select.Instance.SelectedValuesChanged.InvokeAsync(["garden"]));

        // Assert
        Assert.Equal(["garden"], component.Instance.GetEditedRole().Includes.ToArray());
        Assert.True(component.Instance.IsDirty);
    }

    [Fact]
    public async Task WhenTheRoleHasAStatus_ThenItIsShownAsAnError()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Includes = ["ghost"];
        await StatusAssert.NotNullAsync(() => role.Status);

        // Act
        var component = RenderEditor(role);

        // Assert
        var alert = component.Find("[data-testid='role-edit-status']");
        Assert.Contains("ghost", alert.TextContent);
        Assert.Contains("mud-alert-text-error", alert.ClassName);
    }

    [Fact]
    public async Task WhenAnEditRemovesTheCauseOfTheStatus_ThenTheErrorIsGoneBeforeSaving()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Includes = ["ghost"];
        await StatusAssert.NotNullAsync(() => role.Status);
        var component = RenderEditor(role);
        var select = component.FindComponent<RoleSelector>().FindComponent<MudSelect<string>>();

        // Act
        await component.InvokeAsync(() => select.Instance.SelectedValuesChanged.InvokeAsync([]));

        // Assert
        Assert.Empty(component.FindAll("[data-testid='role-edit-status']"));
        Assert.NotNull(role.Status);
    }

    [Fact]
    public async Task WhenAnIncludedRoleStopsCompilingWhileTheDialogIsOpen_ThenTheErrorIsShown()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Includes = ["garden"];
        var component = RenderEditor(role);

        // Act
        Graph.GetRole("garden").Includes = ["ghost"];

        // Assert
        await component.WaitForAssertionAsync(
            () => Assert.Contains("ghost", component.Find("[data-testid='role-edit-status']").TextContent),
            TestTimeouts.Default);
    }

    [Fact]
    public void WhenTheRoleHasNoStatus_ThenNoAlertIsShown()
    {
        // Act
        var component = RenderEditor(Graph.GetRole("kitchen"));

        // Assert
        Assert.Empty(component.FindAll("[data-testid='role-edit-status']"));
    }

    [Fact]
    public async Task WhenTheRoleHasAWarning_ThenItIsShownAsAWarning()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Deny = [new PermissionRule { Paths = ["/Devices"], Actions = [PermissionAction.Read] }];
        await StatusAssert.NotNullAsync(() => role.Warning);

        // Act
        var component = RenderEditor(role);

        // Assert
        var alert = component.Find("[data-testid='role-edit-warning']");
        Assert.Contains("Path pattern '/Devices' names a subject, not a member", alert.TextContent);
        Assert.Contains("mud-alert-text-warning", alert.ClassName);
        Assert.Empty(component.FindAll("[data-testid='role-edit-status']"));
    }

    [Fact]
    public async Task WhenAPathNamingAnEntryIsAdded_ThenTheWarningIsShownBeforeSaving()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Deny = [new PermissionRule { Actions = [PermissionAction.Read] }];
        var component = RenderEditor(role);

        // Act
        await EnterTextAsync(component, "role-edit-deny-rule-0", "rule-paths", "/Devices");

        // Assert
        Assert.StartsWith("Path pattern '/Devices' names a subject, not a member",
            component.Find("[data-testid='role-edit-warning']").TextContent.Trim());
        Assert.Null(role.Warning);
    }

    [Fact]
    public void WhenAgentsUseTheRole_ThenTheirCountIsShownAboveTheTabs()
    {
        // Arrange
        Graph.Service.SetPrincipalRoles(new object(), ["kitchen"]);
        Graph.Service.SetPrincipalRoles(new object(), ["kitchen", BuiltInRoles.ReaderName]);

        // Act
        var component = RenderEditor(Graph.GetRole("kitchen"));

        // Assert
        Assert.Equal("Used by 2 agents", component.Find("[data-testid='role-edit-used-by']").TextContent.Trim());
        Assert.Null(component.Find("[data-testid='role-edit-tabs']").QuerySelector("[data-testid='role-edit-used-by']"));
    }

    [Fact]
    public async Task WhenAnAgentStartsUsingTheRoleWhileTheDialogIsOpen_ThenTheCountFollows()
    {
        // Arrange
        var component = RenderEditor(Graph.GetRole("kitchen"));

        // Act
        Graph.Service.SetPrincipalRoles(new object(), ["kitchen"]);

        // Assert
        await component.WaitForAssertionAsync(
            () => Assert.Equal("Used by 1 agent", component.Find("[data-testid='role-edit-used-by']").TextContent.Trim()),
            TestTimeouts.Default);
    }

    [Fact]
    public async Task WhenTheRoleIsEdited_ThenTheEditedRoleHasTheUnsavedState()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Allow = [new PermissionRule { Actions = [PermissionAction.Read] }];
        var component = RenderEditor(role);

        // Act
        await SetActionAsync(component, 0, "history", true);

        // Assert
        var editedRole = component.Instance.GetEditedRole();
        Assert.Equal("kitchen", editedRole.Name);
        Assert.Equal([PermissionAction.Read, AuthorizationActions.History], editedRole.Allow[0].Actions.ToArray());
        Assert.Equal([PermissionAction.Read], role.Allow[0].Actions.ToArray());
    }

    [Fact]
    public async Task WhenTheRolesAreReloadedWhileTheDialogIsOpen_ThenSavingThrowsAndChangesNothing()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        var component = RenderEditor(role);
        await component.Find("[data-testid='role-edit-add-allow']").ClickAsync(new MouseEventArgs());
        await SetActionAsync(component, 0, "read", true);
        var reloadedRole = new Role();
        Graph.Authorization.Roles = new Dictionary<string, Role>(StringComparer.Ordinal)
        {
            ["kitchen"] = reloadedRole,
            ["garden"] = new Role()
        };

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => component.InvokeAsync(() => component.Instance.SaveAsync(CancellationToken.None)));
        Assert.Equal(ChangedMessage, exception.Message);
        Assert.Same(reloadedRole, Graph.GetRole("kitchen"));
        Assert.Empty(reloadedRole.Allow);
    }

    [Fact]
    public async Task WhenNoAuthorizationHoldsTheRole_ThenSavingThrowsAndChangesNothing()
    {
        // Arrange: in the graph, so that the dialog opens, but outside an Authorization, so that it would be saved nowhere.
        var role = new Role();
        Graph.Root.Children = new Dictionary<string, IInterceptorSubject>(Graph.Root.Children) { ["Loose"] = role };
        var component = RenderEditor(role);
        await component.Find("[data-testid='role-edit-add-allow']").ClickAsync(new MouseEventArgs());
        await SetActionAsync(component, 0, "read", true);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => component.InvokeAsync(() => component.Instance.SaveAsync(CancellationToken.None)));
        Assert.Equal("The role is not part of an Authorization subject and cannot be saved.", exception.Message);
        Assert.Empty(role.Allow);
    }

    [Fact]
    public async Task WhenAnotherDialogSavedTheRoleWhileThisOneWasOpen_ThenSavingThrowsAndKeepsTheOtherSave()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        var first = RenderEditor(role);
        var second = RenderEditor(role);
        await first.Find("[data-testid='role-edit-add-deny']").ClickAsync(new MouseEventArgs());
        await SetActionAsync(first, 0, "read", true);
        await first.InvokeAsync(() => first.Instance.SaveAsync(CancellationToken.None));

        // The save makes the second dialog render again from a background thread, so the button is found and clicked
        // in one dispatch that no render can come between.
        await second.InvokeAsync(() => second.Find("[data-testid='role-edit-add-allow']").ClickAsync(new MouseEventArgs()));
        await SetActionAsync(second, 0, "read", true);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => second.InvokeAsync(() => second.Instance.SaveAsync(CancellationToken.None)));
        Assert.Equal(ChangedMessage, exception.Message);
        Assert.Equal([new PermissionRule { Actions = [PermissionAction.Read] }], Graph.GetRole("kitchen").Deny);
        Assert.Empty(Graph.GetRole("kitchen").Allow);
    }

    [Fact]
    public async Task WhenAnotherEditLandsRightAfterASave_ThenTheNextSaveIsRefusedAndKeepsIt()
    {
        // Arrange
        var component = RenderEditor(Graph.GetRole("kitchen"));
        await component.Find("[data-testid='role-edit-add-allow']").ClickAsync(new MouseEventArgs());
        await SetActionAsync(component, 0, "read", true);
        await component.InvokeAsync(() => component.Instance.SaveAsync(CancellationToken.None));
        var otherEdit = Graph.Authorization.EditRole(Graph.GetRole("kitchen"), [BuiltInRoles.ReaderName], [], [], Graph.Service);
        await SetActionAsync(component, 0, "write", true);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => component.InvokeAsync(() => component.Instance.SaveAsync(CancellationToken.None)));
        Assert.Equal(ChangedMessage, exception.Message);
        Assert.Same(otherEdit, Graph.GetRole("kitchen"));
        Assert.True(component.Instance.IsDirty);
    }

    [Fact]
    public async Task WhenTheEditedRoleCompletesAnIncludeCycle_ThenSavingThrowsTheErrorAndChangesNothing()
    {
        // Arrange
        Graph.Authorization.EditRole(Graph.GetRole("garden"), ["kitchen"], [], [], Graph.Service);
        var role = Graph.GetRole("kitchen");
        var component = RenderEditor(role);
        var select = component.FindComponent<RoleSelector>().FindComponent<MudSelect<string>>();
        await component.InvokeAsync(() => select.Instance.SelectedValuesChanged.InvokeAsync(["garden"]));

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => component.InvokeAsync(() => component.Instance.SaveAsync(CancellationToken.None)));
        Assert.Contains("includes itself", exception.Message);
        Assert.Equal(exception.Message, component.Find("[data-testid='role-edit-status']").TextContent.Trim());
        Assert.Same(role, Graph.GetRole("kitchen"));
        Assert.True(component.Instance.IsDirty);
    }

    [Fact]
    public async Task WhenAnotherRoleIsEditedWhileTheDialogIsOpen_ThenTheRoleCanBeSaved()
    {
        // Arrange
        var component = RenderEditor(Graph.GetRole("kitchen"));
        await component.Find("[data-testid='role-edit-add-allow']").ClickAsync(new MouseEventArgs());
        await SetActionAsync(component, 0, "read", true);
        Graph.Authorization.EditRole(Graph.GetRole("garden"), [BuiltInRoles.ReaderName], [], [], Graph.Service);

        // Act
        await component.InvokeAsync(() => component.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.Equal([new PermissionRule { Actions = [PermissionAction.Read] }], Graph.GetRole("kitchen").Allow);
        Assert.Equal([BuiltInRoles.ReaderName], Graph.GetRole("garden").Includes);
    }

    [Fact]
    public async Task WhenAnAgentStartsUsingTheRoleAfterASave_ThenTheCountFollows()
    {
        // Arrange
        var component = RenderEditor(Graph.GetRole("kitchen"));
        await component.Find("[data-testid='role-edit-add-allow']").ClickAsync(new MouseEventArgs());
        await SetActionAsync(component, 0, "read", true);
        await component.InvokeAsync(() => component.Instance.SaveAsync(CancellationToken.None));

        // Act
        Graph.Service.SetPrincipalRoles(new object(), ["kitchen"]);

        // Assert
        await component.WaitForAssertionAsync(
            () => Assert.Equal("Used by 1 agent", component.Find("[data-testid='role-edit-used-by']").TextContent.Trim()),
            TestTimeouts.Default);
    }

    [Fact]
    public async Task WhenTheDialogSavesTwice_ThenTheSecondSaveIsNoConcurrentChange()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        var component = RenderEditor(role);
        await component.Find("[data-testid='role-edit-add-allow']").ClickAsync(new MouseEventArgs());
        await SetActionAsync(component, 0, "read", true);
        await component.InvokeAsync(() => component.Instance.SaveAsync(CancellationToken.None));

        // Act
        await SetActionAsync(component, 0, "write", true);
        await component.InvokeAsync(() => component.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.Equal([new PermissionRule { Actions = [PermissionAction.Read, PermissionAction.Write] }], Graph.GetRole("kitchen").Allow);
    }

    [Fact]
    public async Task WhenTheRoleMovesToAnotherAuthorizationWhileTheDialogIsOpen_ThenSavingThrows()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        var component = RenderEditor(role);
        await component.Find("[data-testid='role-edit-add-allow']").ClickAsync(new MouseEventArgs());
        await SetActionAsync(component, 0, "read", true);
        Graph.Root.Children = new Dictionary<string, IInterceptorSubject>(Graph.Root.Children)
        {
            ["Authorization"] = new Authorization
            {
                Roles = new Dictionary<string, Role>(StringComparer.Ordinal) { ["kitchen"] = role }
            }
        };

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => component.InvokeAsync(() => component.Instance.SaveAsync(CancellationToken.None)));
        Assert.Equal(ChangedMessage, exception.Message);
        Assert.Same(role, Graph.GetRole("kitchen"));
    }

    [Fact]
    public async Task WhenTheRoleIsRenamedWhileTheDialogIsOpen_ThenSavingThrowsAndKeepsTheRename()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        var component = RenderEditor(role);
        await component.Find("[data-testid='role-edit-add-allow']").ClickAsync(new MouseEventArgs());
        await SetActionAsync(component, 0, "read", true);
        Graph.Authorization.Roles = new Dictionary<string, Role> { ["pantry"] = new(), ["garden"] = Graph.GetRole("garden") };

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => component.InvokeAsync(() => component.Instance.SaveAsync(CancellationToken.None)));
        Assert.Equal(ChangedMessage, exception.Message);
        Assert.Equal("kitchen", component.Instance.GetEditedRole().Name);
        Assert.Equal(["pantry", "garden"], Graph.Authorization.Roles.Keys);
        Assert.Empty(Graph.GetRole("pantry").Allow);
    }
}
