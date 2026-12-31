using Bunit;
using HomeBlaze.Authorization.Tests;
using HomeBlaze.Components.Editors;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Xunit;

namespace HomeBlaze.Authorization.Components.Tests;

/// <summary>
/// Saves a role through the panel that hosts its editor in the edit dialog, over a storage that holds the Authorization.
/// </summary>
public sealed class RoleEditPanelTests : RoleEditorTestContext
{
    private readonly Authorization _authorization;
    private readonly Role _role;
    private readonly RecordingConfigurationWriter _storage;

    public RoleEditPanelTests()
    {
        _authorization = Graph.Authorization;
        _role = Graph.GetRole("kitchen");
        _storage = new RecordingConfigurationWriter
        {
            Children = new Dictionary<string, IInterceptorSubject> { ["Authorization"] = _authorization }
        };
        Graph.Root.Children = new Dictionary<string, IInterceptorSubject> { ["Files"] = _storage };
    }

    [Fact]
    public async Task WhenARoleIsSaved_ThenTheAuthorizationIsWrittenOnceAndReportedAsSaved()
    {
        // Act
        var isSaved = await SaveWithNewAllowRuleAsync();

        // Assert
        Assert.True(isSaved);
        Assert.NotSame(_role, _authorization.Roles["kitchen"]);
        Assert.Equal([new PermissionRule { Actions = [PermissionAction.Read] }], _authorization.Roles["kitchen"].Allow);
        Assert.Same(_authorization, Assert.Single(_storage.Writes).Subject);
        AssertSnackbar(Severity.Info, "Configuration saved.");
    }

    [Fact]
    public async Task WhenTheStorageWritesNothing_ThenTheWarningIsShownOnce()
    {
        // Arrange
        _storage.IsWriting = false;

        // Act
        await SaveWithNewAllowRuleAsync();

        // Assert
        Assert.Single(_storage.Writes);
        AssertSnackbar(Severity.Warning, "Configuration applied but not saved. It will be lost on restart.");
    }

    [Fact]
    public async Task WhenTheWriteFails_ThenItsErrorIsShown()
    {
        // Arrange
        _storage.WriteException = new IOException("disk full");

        // Act
        await SaveWithNewAllowRuleAsync();

        // Assert
        AssertSnackbar(Severity.Error, "Error saving configuration: disk full");
    }

    [Fact]
    public async Task WhenTheRoleWasChangedSinceItWasOpened_ThenTheErrorIsShownAndNothingIsWritten()
    {
        // Arrange
        var panel = await RenderWithNewAllowRuleAsync();
        var changedRole = _authorization.EditRole(_role, [BuiltInRoles.ReaderName], [], [], Graph.Service);

        // Act
        var isSaved = await panel.InvokeAsync(() => panel.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.False(isSaved);
        Assert.Same(changedRole, _authorization.Roles["kitchen"]);
        Assert.Empty(_storage.Writes);
        AssertSnackbar(
            Severity.Error,
            "Error saving configuration: The role was changed, renamed or deleted, or its file was reloaded, since it was opened. Open it again and repeat the change.");
    }

    private async Task<bool> SaveWithNewAllowRuleAsync()
    {
        var panel = await RenderWithNewAllowRuleAsync();
        return await panel.InvokeAsync(() => panel.Instance.SaveAsync(CancellationToken.None));
    }

    private async Task<IRenderedComponent<SubjectEditPanel>> RenderWithNewAllowRuleAsync()
    {
        var panel = Render<SubjectEditPanel>(parameters => parameters.Add(component => component.Subject, _role));
        var editor = panel.FindComponent<RoleEditComponent>();
        await editor.Find("[data-testid='role-edit-add-allow']").ClickAsync(new MouseEventArgs());
        await SetActionAsync(editor, 0, "read", true);
        return panel;
    }

    private void AssertSnackbar(Severity severity, string message)
    {
        var snackbar = Assert.Single(Services.GetRequiredService<ISnackbar>().ShownSnackbars);
        Assert.Equal(severity, snackbar.Severity);
        Assert.Equal(message, snackbar.Message);
    }
}
