using System.Text.Json.Nodes;
using HomeBlaze.Abstractions;
using HomeBlaze.AI.Agents;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components.Abstractions.Access;
using HomeBlaze.Authentication;
using HomeBlaze.Authorization;
using HomeBlaze.E2E.Tests.Infrastructure;
using HomeBlaze.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Testing;
using Xunit.Abstractions;

namespace HomeBlaze.E2E.Tests;

/// <summary>
/// E2E tests for adding and renaming a custom role with the operations of the Authorization subject and its roles,
/// deleting it with the Delete button of its pane, editing its rules in its dialog, and giving the role to an agent.
/// </summary>
[Collection(nameof(PlaywrightCollection))]
[Trait("Category", "Integration")]
public class AuthorizationRoleTests
{
    private const string AgentPath = "Agents/TestAgent";
    private const string RoleName = "state-reader";
    private const string RenamedRoleName = "state-watcher";
    private static readonly string TypeName = typeof(IConfigurable).FullName!;

    private readonly PlaywrightFixture _fixture;
    private readonly ITestOutputHelper _output;

    public AuthorizationRoleTests(PlaywrightFixture fixture, ITestOutputHelper output)
    {
        _fixture = fixture;
        _output = output;
    }

    [Fact]
    public async Task WhenARoleIsAddedEditedGivenToAnAgentRenamedAndDeletedInTheUi_ThenTheRoleStoreHoldsItAndTheAgentFollowsTheRename()
    {
        // Arrange
        var registry = _fixture.ServerServices.GetRequiredService<IInterceptorSubjectContext>().GetService<ISubjectRegistry>();
        var resolver = _fixture.ServerServices.GetRequiredService<SubjectPathResolver>();
        var roleStore = _fixture.ServerServices.GetRequiredService<RoleStore>();
        var agent = Assert.IsType<LlmAgent>(resolver.ResolveSubject("/" + AgentPath, PathStyle.Canonical, relativeTo: null, FixedPermissions.Unrestricted));
        var authorizationFilePath = _fixture.GetPagePath("Authorization.json");
        var agentFilePath = _fixture.GetPagePath(Path.Combine("Agents", "TestAgent.json"));
        var originalAgentFile = await _fixture.ReadFileAsync(agentFilePath);
        var originalRoles = agent.Roles;

        // The startup adds the single Authorization subject to the root storage, and the roles come from the database.
        var authorization = Assert.Single(registry.KnownSubjects.Keys.OfType<Authorization.Authorization>());
        Assert.True(File.Exists(authorizationFilePath));
        Assert.Null(roleStore.GetConcurrencyStamp(RoleName));
        Assert.Null(roleStore.GetConcurrencyStamp(RenamedRoleName));

        var isCompleted = false;
        try
        {
            // Act: add the role with the operation of the Authorization subject, which has no edit dialog.
            var authorizationPane = await OpenPaneAsync("Authorization");
            await Assertions.Expect(Method(authorizationPane, "Add Role")).ToBeEnabledAsync();
            await Assertions.Expect(authorizationPane.GetByTestId("edit-subject-button")).ToHaveCountAsync(0, new() { Timeout = AssertionTimeouts.Absence });
            await RunOperationAsync(authorizationPane, "Add Role", RoleName, "Adds a custom role without rules");

            // Assert
            await AsyncTestHelpers.WaitUntilAsync(
                () => authorization.Roles.ContainsKey(RoleName) && roleStore.GetConcurrencyStamp(RoleName) is not null,
                message: "The added role was not stored.");

            // Act: add an allow rule in the dialog of the role, which is titled after it.
            var roleDialog = await OpenEditDialogAsync($"Authorization/{RoleName}");
            await Assertions.Expect(roleDialog).ToContainTextAsync($"Edit {RoleName}");
            await roleDialog.GetByTestId("role-edit-tab-allow").ClickAsync();
            await roleDialog.GetByTestId("role-edit-add-allow").ClickAsync();
            var rule = roleDialog.GetByTestId("role-edit-allow-rule-0");
            await rule.GetByTestId($"rule-tag-{MemberTags.State}").CheckAsync();
            await rule.GetByTestId("rule-action-read").CheckAsync();

            // Entered into a field with suggestions and saved at once, without Enter or leaving the field first. Filled
            // rather than typed key by key, which can lose keys when the focus moves or the field renders while typing.
            // The value check catches only a render that replaced the text in the browser before the save, not text the
            // server never received; the failure below shows the roles in memory for that.
            var typesInput = rule.GetByTestId("rule-types").Locator("input");
            await typesInput.FillAsync(TypeName);
            await Assertions.Expect(typesInput).ToHaveValueAsync(TypeName);
            await SaveAsync(roleDialog);

            // Assert
            await AsyncTestHelpers.WaitUntilAsync(
                () => authorization.Roles.TryGetValue(RoleName, out var role) && IsStateReadRule(role.Allow.SingleOrDefault()),
                () => $"The allow rule was not stored. The roles in memory: {DescribeRoles(authorization)}");

            // A full administrator is never refused, also not when the dialog persists the role it saved.
            await Assertions.Expect(roleDialog.Page.GetByText(AccessDeniedTexts.Administer)).ToHaveCountAsync(0, new() { Timeout = AssertionTimeouts.Absence });

            // Roles live in the database only, never in the file of the Authorization subject.
            Assert.Null(JsonNode.Parse(await _fixture.ReadFileAsync(authorizationFilePath))!["roles"]);

            // Act: give the role to the agent in its dialog.
            var agentDialog = await OpenEditDialogAsync(AgentPath);
            var roles = agentDialog.GetByTestId("agent-edit-roles");
            await roles.Locator(".mud-select").First.ClickAsync();
            var options = agentDialog.Page.Locator(".mud-popover-open .mud-list-item");
            await options.Filter(new() { HasTextString = RoleName }).First.ClickAsync();
            await Assertions.Expect(roles.GetByTestId($"agent-edit-role-{RoleName}")).ToBeVisibleAsync();

            // The open list can cover the Save button, so it must be closed before the save.
            await agentDialog.Page.Keyboard.PressAsync("Escape");
            await Assertions.Expect(options).ToHaveCountAsync(0);
            await SaveAsync(agentDialog);

            // Assert
            await AsyncTestHelpers.WaitUntilAsync(
                () => agent.Roles.Contains(RoleName),
                message: "The role was not given to the agent.");

            await AssertAgentSettingsShowRoleAsync(RoleName);

            // Act: rename the role the agent uses with the operation of the role, whose dialog says that its users follow.
            var rolePane = await OpenPaneAsync($"Authorization/{RoleName}");
            await RunOperationAsync(rolePane, "Rename", RenamedRoleName, "The roles, users, agents and automations that name it are given the new name as well.");

            // Assert
            await AsyncTestHelpers.WaitUntilAsync(
                () => !authorization.Roles.ContainsKey(RoleName) &&
                    authorization.Roles.TryGetValue(RenamedRoleName, out var role) && IsStateReadRule(role.Allow.SingleOrDefault()),
                message: "The role was not renamed in the role store.");
            await AsyncTestHelpers.WaitUntilAsync(
                () => agent.Roles.Contains(RenamedRoleName) && !agent.Roles.Contains(RoleName),
                message: "The agent was not given the new name of the role.");
            await AsyncTestHelpers.WaitUntilAsync(
                () =>
                {
                    try
                    {
                        return File.ReadAllText(agentFilePath).Contains(RenamedRoleName, StringComparison.Ordinal);
                    }
                    catch (IOException)
                    {
                        // The server writes the file in place, so a read can meet it held.
                        return false;
                    }
                },
                message: "The new name of the role was not written to the file of the agent.");
            // The roles were invalid for the agent between the rename of the role and of its roles; the configuration written
            // with the new name is applied after the file is written, which clears the status.
            await AsyncTestHelpers.WaitUntilAsync(
                () => agent.StatusMessage?.StartsWith("Invalid roles: ", StringComparison.Ordinal) != true,
                message: "The agent still reports invalid roles after the rename.");

            await AssertAgentSettingsShowRoleAsync(RenamedRoleName);

            // Act: delete the renamed role with the Delete button of its pane while the agent holds it.
            rolePane = await OpenPaneAsync($"Authorization/{RenamedRoleName}");
            await DeleteWithButtonAsync(rolePane, RenamedRoleName);

            // Assert: the role store refuses to delete a role in use.
            var refusal = rolePane.Page.GetByRole(AriaRole.Dialog);
            await Assertions.Expect(refusal).ToContainTextAsync("Delete failed with an error.");
            await Assertions.Expect(refusal).ToContainTextAsync($"The role '{RenamedRoleName}' is used by users, agents or automations; remove it from them first.");
            await refusal.GetByRole(AriaRole.Button, new() { Name = "OK", Exact = true }).ClickAsync();
            Assert.NotNull(roleStore.GetConcurrencyStamp(RenamedRoleName));

            // Act: take the role from the agent and delete it again.
            agent.Roles = originalRoles;
            rolePane = await OpenPaneAsync($"Authorization/{RenamedRoleName}");
            await DeleteWithButtonAsync(rolePane, RenamedRoleName);

            // Assert
            var panes = rolePane.Page.Locator("#scrollContainer [data-testid='subject-pane']");
            await Assertions.Expect(panes).ToHaveCountAsync(2);
            await AsyncTestHelpers.WaitUntilAsync(
                () => !authorization.Roles.ContainsKey(RenamedRoleName) && roleStore.GetConcurrencyStamp(RenamedRoleName) is null,
                message: "The deleted role was not removed from the role store.");
            isCompleted = true;
        }
        finally
        {
            try
            {
                agent.Roles = originalRoles;
                await File.WriteAllTextAsync(agentFilePath, originalAgentFile);

                // Applied now: the pass the write asked for runs up to seconds later, in a later test, and gives the
                // agent the configuration of its file again, such as the CLI path a chat test pointed it at.
                await _fixture.ReconcileStorageAsync();

                // Refused while an agent names the role, so after the agent got its roles back.
                foreach (var name in new[] { RoleName, RenamedRoleName })
                {
                    if (roleStore.GetConcurrencyStamp(name) is { } stamp)
                    {
                        var result = await roleStore.DeleteRoleAsync(name, stamp, CancellationToken.None);
                        Assert.True(result.Succeeded, result.Error);
                    }
                }
            }
            catch (Exception exception) when (!isCompleted)
            {
                // The failure of the test itself is the one to report.
                _output.WriteLine($"Restoring the test data failed: {exception}");
            }
        }
    }

    private async Task AssertAgentSettingsShowRoleAsync(string roleName)
    {
        var agentPage = await _fixture.CreatePageAsync();
        await agentPage.GotoAsync($"{_fixture.ServerAddress}pages/{AgentPath}");
        var settingsTab = agentPage.GetByRole(AriaRole.Tab, new() { Name = "Settings" });
        await Assertions.Expect(settingsTab).ToBeVisibleAsync();
        await agentPage.WaitUntilInteractiveAsync();
        await settingsTab.ClickAsync();
        await Assertions.Expect(agentPage.GetByTestId("agent-settings-roles")).ToContainTextAsync(roleName);
        await Assertions.Expect(agentPage.GetByTestId("agent-settings-roles-error")).ToHaveCountAsync(0, new() { Timeout = AssertionTimeouts.Absence });
    }

    private static bool IsStateReadRule(PermissionRule? rule) =>
        rule is not null &&
        rule.Types.SequenceEqual(new[] { TypeName }) &&
        rule.Tags.SequenceEqual(new[] { MemberTags.State }) &&
        rule.Actions.SequenceEqual(new[] { PermissionAction.Read });

    /// <summary>Opens the subject at the path in the subject browser and returns its pane, the last one.</summary>
    private async Task<ILocator> OpenPaneAsync(string path)
    {
        var page = await SubjectBrowserPage.OpenAsync(_fixture, path);

        // A path that does not resolve ends at an earlier pane, whose buttons belong to another subject.
        var paneCount = path.Split('/', StringSplitOptions.RemoveEmptyEntries).Length + 1;
        var panes = page.Locator("#scrollContainer [data-testid='subject-pane']");
        await Assertions.Expect(panes).ToHaveCountAsync(paneCount);
        return panes.Last;
    }

    /// <summary>Opens the edit dialog of the subject at the path from its pane in the subject browser.</summary>
    private async Task<ILocator> OpenEditDialogAsync(string path)
    {
        var pane = await OpenPaneAsync(path);
        var editButton = pane.GetByTestId("edit-subject-button");
        await Assertions.Expect(editButton).ToBeVisibleAsync();
        await editButton.ClickAsync();

        var dialog = pane.Page.GetByRole(AriaRole.Dialog);
        await Assertions.Expect(dialog).ToBeVisibleAsync();
        await dialog.WaitForDialogFocusAsync();
        return dialog;
    }

    private static ILocator Method(ILocator pane, string title) =>
        pane.Locator(".subject-pane-method").Filter(new() { HasTextString = title });

    /// <summary>
    /// Runs the operation of the pane that takes one text: checks that its dialog shows the description, enters the text,
    /// and waits until the dialog closed.
    /// </summary>
    private static async Task RunOperationAsync(ILocator pane, string title, string text, string description)
    {
        var operation = Method(pane, title);
        await Assertions.Expect(operation).ToBeEnabledAsync();
        await operation.ClickAsync();

        var dialog = pane.Page.GetByRole(AriaRole.Dialog);
        await Assertions.Expect(dialog).ToContainTextAsync(title);
        await Assertions.Expect(dialog).ToContainTextAsync(description);
        await dialog.WaitForDialogFocusAsync();
        await dialog.Locator("input").First.FillAsync(text);
        var execute = dialog.GetByRole(AriaRole.Button, new() { Name = "Execute", Exact = true });
        await Assertions.Expect(execute).ToBeEnabledAsync();
        await execute.ClickAsync();

        // A failing operation opens its error dialog after this one closes; the wait for the file that follows then fails.
        await Assertions.Expect(dialog).ToHaveCountAsync(0);
    }

    /// <summary>
    /// Clicks the Delete button of the pane, which runs the delete operation of its subject, checks that the operation is
    /// not listed among the others and that the confirmation names the subject and carries the operation's description,
    /// and confirms; a refusal opens its error dialog afterwards.
    /// </summary>
    private static async Task DeleteWithButtonAsync(ILocator pane, string name)
    {
        var deleteButton = pane.GetByTestId("delete-subject-button");
        await Assertions.Expect(deleteButton).ToBeEnabledAsync();
        await Assertions.Expect(Method(pane, "Delete")).ToHaveCountAsync(0, new() { Timeout = AssertionTimeouts.Absence });
        await deleteButton.ClickAsync();
        var confirmation = pane.Page.GetByRole(AriaRole.Dialog);
        await Assertions.Expect(confirmation).ToContainTextAsync($"Delete '{name}'?");
        await Assertions.Expect(confirmation).ToContainTextAsync("Refused while users, agents or automations hold it");
        await confirmation.GetByRole(AriaRole.Button, new() { Name = "Delete", Exact = true }).ClickAsync();
    }

    private static async Task SaveAsync(ILocator dialog)
    {
        var saveButton = dialog.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true });
        await Assertions.Expect(saveButton).ToBeEnabledAsync();
        await saveButton.ClickAsync();

        // The notification is the last step of the save, so everything it writes is written by now.
        await Assertions.Expect(dialog.Page.GetByText("Configuration saved.")).ToBeVisibleAsync();
    }

    private static string DescribeRoles(Authorization.Authorization authorization) =>
        string.Join("; ", authorization.Roles
            .Select(role => $"{role.Key}: allow {DescribeRules(role.Value.Allow)}, deny {DescribeRules(role.Value.Deny)}"));

    private static string DescribeRules(IReadOnlyList<PermissionRule> rules) =>
        "[" + string.Join(", ", rules.Select(rule =>
            $"paths=[{string.Join(",", rule.Paths)}] types=[{string.Join(",", rule.Types)}] " +
            $"tags=[{string.Join(",", rule.Tags)}] actions=[{string.Join(",", rule.Actions)}]")) + "]";
}
