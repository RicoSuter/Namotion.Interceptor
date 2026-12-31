using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using MudBlazor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Registry;
using Xunit;

namespace HomeBlaze.Authorization.Components.Tests;

public sealed class RolePreviewTests : RoleEditorTestContext
{
    private const string Allowed = "allowed";
    private const string Denied = "denied";
    private const int AllowTabIndex = 1;
    private const int PreviewTabIndex = 3;

    [Fact]
    public void WhenThePreviewIsShown_ThenItSaysTheAgentToolsMayHideMore()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Includes = [BuiltInRoles.ReaderName];

        // Act
        var component = RenderEditor(role);

        // Assert
        Assert.Contains("The agent tools may hide more, such as subjects of types they do not list and subjects without a member they show.", component.Find("[data-testid='role-preview']").TextContent);
    }

    [Fact]
    public async Task WhenTheRoleIncludesReader_ThenTheChosenSubjectIsReadableWithAMatrixOfItsMembers()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Includes = [BuiltInRoles.ReaderName];
        var component = RenderEditor(role);

        // Act
        await ChoosePathAsync(component, "/Devices");

        // Assert
        var readability = component.Find("[data-testid='role-preview-readable']");
        Assert.Equal("true", readability.GetAttribute("data-readable"));
        Assert.Equal(
            ["Temperature", "Password", "Child", "Start", "Temperature@Minimum"],
            GetMemberNames(component).ToArray());

        Assert.Equal([Allowed, Denied, null, Allowed], GetCellStates(component, "Temperature"));
        Assert.Equal([Allowed, null, Denied, null], GetCellStates(component, "Start"));
        Assert.Equal([Denied, Denied, null, Denied], GetCellStates(component, "Password"));
        Assert.Equal([Allowed, Denied, null, Allowed], GetCellStates(component, "Temperature@Minimum"));
    }

    [Fact]
    public async Task WhenASubjectIsChosen_ThenEachMemberShowsThePathARuleMatchesItBy()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Includes = [BuiltInRoles.ReaderName];
        var component = RenderEditor(role);

        // Act
        await ChoosePathAsync(component, "/Devices/Child");

        // Assert
        Assert.Equal("Devices/Child/Temperature", component.Find("[data-testid='role-preview-path-Temperature']").TextContent.Trim());
        Assert.Equal("Devices/Child/Start", component.Find("[data-testid='role-preview-path-Start']").TextContent.Trim());
        Assert.Equal("Devices/Child/Temperature@Minimum", component.Find("[data-testid='role-preview-path-Temperature@Minimum']").TextContent.Trim());
        Assert.Contains("role-preview-member-path", component.Find("[data-testid='role-preview-path-Start']").ClassName);
    }

    [Fact]
    public async Task WhenAMethodCanBeExecutedButNotRead_ThenItsExecuteCellSaysItCannotBeUsed()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Allow = [new PermissionRule { Paths = ["**/Start"], Actions = [AuthorizationActions.Execute] }];
        var component = RenderEditor(role);
        await ChoosePathAsync(component, "/Devices");

        // Act
        await component.Find("[data-testid='role-preview-cell-Start-execute'] button").ClickAsync(new MouseEventArgs());

        // Assert
        Assert.Equal([Denied, null, Allowed, null], GetCellStates(component, "Start"));
        Assert.Equal("execute-without-read", component.Find("[data-testid='role-preview-cell-Start-execute']").GetAttribute("data-note"));
        Assert.Equal("Start, execute: allowed, cannot be used",
            component.Find("[data-testid='role-preview-cell-Start-execute'] button").GetAttribute("aria-label"));
        Assert.Equal("Start, read: denied", component.Find("[data-testid='role-preview-cell-Start-read'] button").GetAttribute("aria-label"));
        Assert.Null(component.Find("[data-testid='role-preview-cell-Start-read']").GetAttribute("data-note"));
        Assert.Contains(
            "It cannot be used, as read is denied: A method is listed and run only when it is readable.",
            component.Find("[data-testid='role-preview-explanation']").TextContent);
    }

    [Fact]
    public async Task WhenACellIsDeniedByTheEditedRole_ThenItsExplanationNamesTheRule()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Allow = [new PermissionRule { Actions = [PermissionAction.Read, PermissionAction.Write] }];
        role.Deny = [new PermissionRule { Paths = ["Devices/Temperature"], Actions = [PermissionAction.Write] }];
        var component = RenderEditor(role);
        await ChoosePathAsync(component, "/Devices");

        // Act
        await component.Find("[data-testid='role-preview-cell-Temperature-write'] button").ClickAsync(new MouseEventArgs());

        // Assert
        const string expected =
            "Denied by kitchen: deny write · paths: Devices/Temperature. " +
            "It overrides kitchen: allow read, write.";
        Assert.Equal($"Temperature, write: {expected}", component.Find("[data-testid='role-preview-explanation']").TextContent.Trim());
        Assert.Contains(component.FindComponents<MudTooltip>(), tooltip => tooltip.Instance.Text == expected);
    }

    [Fact]
    public async Task WhenASecretIsDeniedByASystemRule_ThenItsExplanationSaysSo()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Allow = [new PermissionRule { Actions = [PermissionAction.Read] }];
        var component = RenderEditor(role);
        await ChoosePathAsync(component, "/Devices");

        // Act
        await component.Find("[data-testid='role-preview-cell-Password-read'] button").ClickAsync(new MouseEventArgs());

        // Assert
        Assert.Equal(
            "Password, read: Denied by a system rule: deny read, write, history · tags: secret.",
            component.Find("[data-testid='role-preview-explanation']").TextContent.Trim());
    }

    [Fact]
    public async Task WhenARuleNamesSecret_ThenTheExplanationSaysTheSystemRuleOverridesIt()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Allow = [new PermissionRule { Actions = [PermissionAction.Read] }, new PermissionRule { Tags = [MemberTags.Secret], Actions = [PermissionAction.Read] }];
        var component = RenderEditor(role);
        await ChoosePathAsync(component, "/Devices");

        // Act
        await component.Find("[data-testid='role-preview-cell-Password-read'] button").ClickAsync(new MouseEventArgs());

        // Assert
        Assert.Equal(
            "Password, read: Denied by a system rule: deny read, write, history · tags: secret. " +
            "It overrides kitchen: allow read · tags: secret.",
            component.Find("[data-testid='role-preview-explanation']").TextContent.Trim());
    }

    [Fact]
    public async Task WhenAnOptInMemberIsDeniedBySystemRule_ThenItsExplanationHasNoOptInHint()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Includes = [BuiltInRoles.ReaderName];
        var component = RenderEditor(role);
        await ChoosePathAsync(component, "/Authorization/kitchen");

        // Act
        await component.Find("[data-testid='role-preview-cell-Allow-read'] button").ClickAsync(new MouseEventArgs());

        // Assert
        Assert.Equal(
            "Allow, read: Denied by a system rule: deny read, write, execute, history · types: HomeBlaze.Authorization.Authorization, HomeBlaze.Authorization.Role.",
            component.Find("[data-testid='role-preview-explanation']").TextContent.Trim());
    }

    [Fact]
    public async Task WhenNoRoleAllowsAnAction_ThenItsExplanationSaysSo()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Allow = [new PermissionRule { Paths = ["**/Temperature"], Actions = [PermissionAction.Read] }];
        var component = RenderEditor(role);
        await ChoosePathAsync(component, "/Devices");

        // Act
        await component.Find("[data-testid='role-preview-cell-Temperature-write'] button").ClickAsync(new MouseEventArgs());

        // Assert
        Assert.Equal("Temperature, write: No role allows it.", component.Find("[data-testid='role-preview-explanation']").TextContent.Trim());
    }

    [Fact]
    public async Task WhenAnActionDoesNotApplyToAMember_ThenItsCellShowsADashLabeledAsNotApplying()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Includes = [BuiltInRoles.ReaderName];
        var component = RenderEditor(role);

        // Act
        await ChoosePathAsync(component, "/Devices");

        // Assert
        var notApplicable = component.Find("[data-testid='role-preview-cell-Temperature-execute']");
        Assert.Null(notApplicable.GetAttribute("data-decision"));
        Assert.Equal("–", notApplicable.TextContent.Trim());
        var dash = notApplicable.QuerySelector(".role-preview-not-applicable");
        Assert.Equal("img", dash?.GetAttribute("role"));
        Assert.Equal("Does not apply", dash?.GetAttribute("aria-label"));
        Assert.Null(component.Find("[data-testid='role-preview-cell-Temperature-read']").QuerySelector(".role-preview-not-applicable"));
    }

    [Fact]
    public async Task WhenAnUnsavedRuleChanges_ThenTheMatrixChangesAndTheRoleIsNotWritten()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Allow = [new PermissionRule { Actions = [PermissionAction.Read] }];
        var savedAllow = role.Allow;
        var component = RenderEditor(role);
        await ChoosePathAsync(component, "/Devices");
        Assert.Equal([Allowed, Denied, null, Denied], GetCellStates(component, "Temperature"));

        // Act
        await ActivateTabAsync(component, AllowTabIndex);
        await SetActionAsync(component, 0, "write", true);
        await ActivateTabAsync(component, PreviewTabIndex);

        // Assert
        Assert.Equal("/Devices", component.Find("[data-testid='role-preview-path'] input").GetAttribute("value"));
        Assert.Equal([Allowed, Allowed, null, Denied], GetCellStates(component, "Temperature"));
        Assert.Same(savedAllow, role.Allow);
    }

    [Fact]
    public async Task WhenThePreviewIsShown_ThenTheSubjectIsBrowsedWithAButtonTheKeyboardReaches()
    {
        // Arrange
        var component = RenderEditor(Graph.GetRole("kitchen"));

        // Act
        await ActivateTabAsync(component, PreviewTabIndex);

        // Assert
        var browse = component.Find("[data-testid='role-preview-path'] [data-testid='subject-path-field-browse']");
        Assert.Equal("Browse Subject", browse.GetAttribute("aria-label"));
        Assert.Null(browse.GetAttribute("tabindex"));
    }

    [Fact]
    public async Task WhenAnIncludedRoleIsSavedElsewhere_ThenTheMatrixFollowsIt()
    {
        // Arrange
        var garden = Graph.GetRole("garden");
        garden.Allow = [new PermissionRule { Paths = ["**/Temperature"], Actions = [PermissionAction.Read] }];
        var role = Graph.GetRole("kitchen");
        role.Includes = ["garden"];
        var component = RenderEditor(role);
        await ChoosePathAsync(component, "/Devices");

        // Act
        garden.Allow = [new PermissionRule { Paths = ["**/Temperature"], Actions = [PermissionAction.Write] }];

        // Assert
        await component.WaitForAssertionAsync(
            () => Assert.Equal([Denied, Allowed, null, Denied], GetCellStates(component, "Temperature")),
            TestTimeouts.Default);
    }

    [Fact]
    public async Task WhenAGetterThrows_ThenTheMatrixListsTheMemberWithoutCallingIt()
    {
        // Arrange
        var isGetterThrowing = false;
        Graph.Devices.TryGetRegisteredSubject()!.AddProperty(
            "Broken", typeof(object), _ => isGetterThrowing ? throw new InvalidOperationException("The getter was called.") : null, null);
        isGetterThrowing = true;
        var role = Graph.GetRole("kitchen");
        role.Includes = [BuiltInRoles.ReaderName];
        var component = RenderEditor(role);

        // Act
        await ChoosePathAsync(component, "/Devices");

        // Assert
        Assert.Contains("Broken", GetMemberNames(component));
        Assert.Equal([Allowed, Denied, null, Allowed], GetCellStates(component, "Broken"));
    }

    [Fact]
    public async Task WhenTheSubjectIsHidden_ThenTheUnreadableLinkIsShown()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Allow = [new PermissionRule { Actions = [PermissionAction.Read] }];
        role.Deny = [new PermissionRule { Paths = ["Devices/Child"], Actions = [PermissionAction.Read] }];
        var component = RenderEditor(role);

        // Act
        await ChoosePathAsync(component, "/Devices/Child");

        // Assert
        var readability = component.Find("[data-testid='role-preview-readable']");
        Assert.Equal("false", readability.GetAttribute("data-readable"));
        Assert.Equal("Not readable: the property Child of /Devices may not be read.", readability.TextContent.Trim());
    }

    [Fact]
    public async Task WhenNoMemberIsReadable_ThenTheSubjectIsHidden()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Allow = [new PermissionRule { Types = ["Tests.Unknown"], Actions = [PermissionAction.Read] }];
        var component = RenderEditor(role);

        // Act
        await ChoosePathAsync(component, "/Devices");

        // Assert
        var readability = component.Find("[data-testid='role-preview-readable']");
        Assert.Equal("false", readability.GetAttribute("data-readable"));
        Assert.Equal("Not readable: no member may be read.", readability.TextContent.Trim());
    }

    [Fact]
    public async Task WhenTheRoleDoesNotCompile_ThenTheErrorIsShownAboveTheTabsInsteadOfTheMatrix()
    {
        // Arrange
        var role = Graph.GetRole("kitchen");
        role.Includes = ["ghost"];
        var component = RenderEditor(role);

        // Act
        await ChoosePathAsync(component, "/Devices");

        // Assert
        Assert.Contains("ghost", Assert.Single(component.FindAll("[data-testid='role-edit-status']")).TextContent);
        Assert.Empty(component.FindAll("[data-testid='role-preview-matrix']"));
        Assert.Empty(component.FindAll("[data-testid='role-preview-not-found']"));
    }

    [Fact]
    public async Task WhenNoSubjectHasThePath_ThenItIsSaid()
    {
        // Arrange
        var component = RenderEditor(Graph.GetRole("kitchen"));

        // Act
        await ChoosePathAsync(component, "/Nowhere");

        // Assert
        Assert.NotEmpty(component.FindAll("[data-testid='role-preview-not-found']"));
        Assert.Empty(component.FindAll("[data-testid='role-preview-matrix']"));
    }

    private static async Task ChoosePathAsync(IRenderedComponent<RoleEditComponent> component, string path)
    {
        await ActivateTabAsync(component, PreviewTabIndex);
        await component.Find("[data-testid='role-preview-path'] input").InputAsync(new ChangeEventArgs { Value = path });
    }

    private static Task ActivateTabAsync(IRenderedComponent<RoleEditComponent> component, int index)
    {
        var tabs = component.FindComponent<MudTabs>();
        return component.InvokeAsync(() => tabs.Instance.ActivatePanelAsync(index));
    }

    private static IReadOnlyList<string> GetMemberNames(IRenderedComponent<RoleEditComponent> component) =>
        component.FindAll("[data-testid='role-preview-matrix'] [data-member]").Select(row => row.GetAttribute("data-member")!).ToList();

    // In the order read, write, execute, history; null where the action does not apply.
    private static IReadOnlyList<string?> GetCellStates(IRenderedComponent<RoleEditComponent> component, string member) =>
        AuthorizationActions.All
            .Select(action => component.Find($"[data-testid='role-preview-cell-{member}-{action.Name}']").GetAttribute("data-decision"))
            .ToList();
}
