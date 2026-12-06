using System.Reflection;
using Bunit;
using HomeBlaze.Abstractions;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components.Abstractions.Access;
using HomeBlaze.Components.Abstractions.TimeZones;
using HomeBlaze.Components.Tests.Access;
using HomeBlaze.Components.Tests.Models;
using HomeBlaze.Host.Components.Browser;
using HomeBlaze.Host.Preferences;
using HomeBlaze.Host.Services.Display;
using HomeBlaze.Host.Services.Navigation;
using HomeBlaze.Services;
using HomeBlaze.Services.Components;
using HomeBlaze.Services.Metadata;
using HomeBlaze.Storage;
using HomeBlaze.Storage.Abstractions.Metadata;
using HomeBlaze.Storage.Blazor.Files;
using HomeBlaze.Storage.Metadata;
using HomeBlaze.Storage.Blazor.Tests;
using HomeBlaze.Storage.Files;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using MudBlazor;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Host.Tests;

/// <summary>
/// The pane of a subject shows its edit, delete and reorder buttons only to a viewer who may make the change, and the browser
/// deletes a subject only when the viewer may administer the member that holds it, also when its button was clicked.
/// </summary>
public sealed class SubjectPaneGateTests : BrowserTestContext
{
    private PageTestGraph _graph = null!;
    private IRenderedComponent<MudDialogProvider>? _dialogProvider;

    protected override IEnumerable<Assembly> ComponentAssemblies =>
        [typeof(MarkdownFileEditComponent).Assembly, typeof(SubjectPaneGateTests).Assembly];

    public override async Task InitializeAsync()
    {
        _graph = await PageTestGraph.CreateAsync("Some text.");
        await _graph.AddJsonFileAsync("data.json", "{}");
        var rootManager = _graph.Services.GetRequiredService<RootManager>();
        rootManager.Root = _graph.Storage;
        Services.AddSingleton(rootManager);
        Services.AddSingleton(_graph.Services.GetRequiredService<SubjectPathResolver>());
    }

    private MarkdownFile Page => _graph.Page;

    private IEnumerable<string?> SnackbarMessages => Services.GetRequiredService<ISnackbar>().ShownSnackbars.Select(snackbar => snackbar.Message);

    [Fact]
    public void WhenTheViewerMayNotAdministerTheMemberThatHoldsAFile_ThenItsPaneShowsNoDeleteButton()
    {
        // Arrange
        Permissions.CannotAdminister.Add(GetMember(_graph.Storage, nameof(FluentStorageContainer.Children)));

        // Act
        var panel = RenderPanel(Page);

        // Assert
        Assert.Empty(panel.FindAll("button[aria-label='Delete']"));
    }

    [Fact]
    public void WhenTheViewerMayAdministerTheMemberThatHoldsAFile_ThenItsPaneShowsTheDeleteButton()
    {
        // Act
        var panel = RenderPanel(Page);

        // Assert
        Assert.Single(panel.FindAll("button[aria-label='Delete']"));
    }

    [Fact]
    public void WhenTheViewerMayNeitherEditNorAdministerTheContentOfAPage_ThenItsPaneShowsNoEditButton()
    {
        // Arrange
        Permissions.CannotEdit.Add(GetMember(Page, nameof(MarkdownFile.Content)));
        Permissions.CannotAdminister.Add(GetMember(Page, nameof(MarkdownFile.Content)));

        // Act
        var panel = RenderPanel(Page);

        // Assert
        Assert.Empty(panel.FindAll("[data-testid='edit-subject-button']"));
    }

    [Fact]
    public void WhenTheViewerMayNotAdministerOneConfigurationMember_ThenThePaneShowsNoEditButton()
    {
        // Arrange
        Permissions.CannotAdminister.Add(GetMember(_graph.Door, nameof(TestDoor.IsOpen)));

        // Act
        var panel = RenderPanel(_graph.Door);

        // Assert
        Assert.Empty(panel.FindAll("[data-testid='edit-subject-button']"));
    }

    [Fact]
    public void WhenTheViewerMayAdministerEveryConfigurationMember_ThenThePaneShowsTheEditButton()
    {
        // Act
        var panel = RenderPanel(_graph.Door);

        // Assert
        Assert.Single(panel.FindAll("[data-testid='edit-subject-button']"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhenTheEditOperationOfASubjectWithoutConfigurationIsEnabledOrDisabled_ThenThePaneShowsTheEditButtonOnlyWhenEnabledAndNeverTheSaveButton(bool isLocked)
    {
        // Arrange
        var subject = AddToStorage(new OperationSavedSubject { IsLocked = isLocked });

        // Act
        var panel = RenderPanel(subject);

        // Assert
        Assert.Equal(isLocked ? 0 : 1, panel.FindAll("[data-testid='edit-subject-button']").Count);
        Assert.DoesNotContain(panel.FindAll("button.subject-pane-method"), button => button.TextContent.Contains("Save", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhenThePaneOfAFolderWithoutMetadataRenders_ThenTheCheckOfItsReorderButtonAddsNoProperty(bool mayWriteMetadata)
    {
        // Arrange
        if (!mayWriteMetadata)
        {
            Permissions.CannotWriteMetadata.Add((_graph.Storage, null));
        }

        var storage = _graph.Storage.TryGetRegisteredSubject()!;
        var pathResolver = Services.GetRequiredService<SubjectPathResolver>();
        var propertyCount = storage.Properties.Length;
        var pathsVersion = pathResolver.PathsVersion;

        // Act
        var panel = RenderPanel(_graph.Storage);

        // Assert
        Assert.Equal(mayWriteMetadata ? 1 : 0, panel.FindAll("[data-testid='reorder-children-button']").Count);
        Assert.Null(storage.TryGetProperty(KnownAttributes.Metadata));
        Assert.Equal(propertyCount, storage.Properties.Length);
        Assert.Equal(pathsVersion, pathResolver.PathsVersion);
    }

    [Fact]
    public async Task WhenTheViewerMayNoLongerWriteTheMetadataOfAFolderWhenAChildIsDropped_ThenTheOrderIsKept()
    {
        // Arrange
        var panel = RenderPanel(_graph.Storage);
        await panel.Find("[data-testid='reorder-children-button']").ClickAsync(new MouseEventArgs());
        var order = _graph.Storage.ChildOrder;

        // Act
        Permissions.CannotWriteMetadata.Add((_graph.Storage, null));
        await panel.InvokeAsync(() => panel.Instance.OnChildDropped("data.json", "page.md"));

        // Assert
        Assert.Equal(order, _graph.Storage.ChildOrder);
        Assert.Contains("Your roles do not allow changing this.", SnackbarMessages);
    }

    [Fact]
    public void WhenTheViewerMayNoLongerAdministerTheMemberThatHoldsAFileWhenDeleteIsClicked_ThenTheBrowserKeepsTheFile()
    {
        // Arrange
        var browser = RenderBrowser("page.md");
        var deleteButton = browser.Find("button[aria-label='Delete']");

        // Act
        Permissions.CannotAdminister.Add(GetMember(_graph.Storage, nameof(FluentStorageContainer.Children)));
        deleteButton.Click();

        // Assert
        Assert.Same(Page, _graph.Storage.Children["page.md"]);
        Assert.DoesNotContain("Delete Subject", _dialogProvider!.Markup, StringComparison.Ordinal);
        Assert.Contains(AccessDeniedTexts.Administer, SnackbarMessages);
    }

    [Fact]
    public void WhenAnOperationIsDisabledWithAReason_ThenItsButtonIsDisabledWithTheReasonAsTooltip()
    {
        // Arrange
        var member = ((IInterceptorSubject)_graph.Storage).TryGetMethodMember(nameof(FluentStorageContainer.CreateMarkdownFileAsync))!;
        member.AddAttribute<bool>(KnownAttributes.IsEnabled, _ => false);
        member.AddAttribute<string?>(KnownAttributes.DisabledReason, _ => "Not while the storage is read-only.");

        // Act
        var panel = RenderPanel(_graph.Storage);

        // Assert
        var button = panel.FindAll("button.subject-pane-method").Single(candidate => candidate.TextContent.Contains(member.TryGetMethodMetadata()!.Title, StringComparison.Ordinal));
        Assert.True(button.HasAttribute("disabled"));
        Assert.Equal("Not while the storage is read-only.", button.GetAttribute("title"));
    }

    [Fact]
    public void WhenTheViewerMayNotInvokeAnOperationWithADescription_ThenItsTooltipSaysWhyInsteadOfTheDescription()
    {
        // Arrange
        var member = ((IInterceptorSubject)_graph.Storage).TryGetMethodMember(nameof(FluentStorageContainer.CreateMarkdownFileAsync))!;
        var metadata = member.TryGetMethodMetadata()!;
        Permissions.CannotInvoke.Add(member);

        // Act
        var panel = RenderPanel(_graph.Storage);

        // Assert
        var tooltip = panel.FindComponents<MudTooltip>()
            .Single(candidate => candidate.FindAll("button.subject-pane-method").Any(button => button.TextContent.Contains(metadata.Title, StringComparison.Ordinal)));
        var content = Render(tooltip.Instance.TooltipContent!).Markup;
        Assert.Contains(AccessDeniedTexts.Tooltip, content, StringComparison.Ordinal);
        Assert.DoesNotContain(metadata.Description!, content, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenAnOperationIsEnabled_ThenItsButtonShowsNoReason()
    {
        // Arrange
        var member = ((IInterceptorSubject)_graph.Storage).TryGetMethodMember(nameof(FluentStorageContainer.CreateMarkdownFileAsync))!;
        member.AddAttribute<string?>(KnownAttributes.DisabledReason, _ => "Not while the storage is read-only.");

        // Act
        var panel = RenderPanel(_graph.Storage);

        // Assert
        var button = panel.FindAll("button.subject-pane-method").Single(candidate => candidate.TextContent.Contains(member.TryGetMethodMetadata()!.Title, StringComparison.Ordinal));
        Assert.False(button.HasAttribute("disabled"));
        Assert.Null(button.GetAttribute("title"));
    }

    private static RegisteredSubjectProperty GetMember(IInterceptorSubject subject, string name) =>
        subject.TryGetRegisteredSubject()!.TryGetProperty(name)!;

    private TSubject AddToStorage<TSubject>(TSubject subject)
        where TSubject : IInterceptorSubject
    {
        _graph.Storage.Children = new Dictionary<string, IInterceptorSubject>(_graph.Storage.Children) { ["edited"] = subject };
        return subject;
    }

    private IRenderedComponent<SubjectPropertyPanel> RenderPanel(IInterceptorSubject subject) =>
        Render<SubjectPropertyPanel>(parameters => parameters
            .Add(panel => panel.Subject, subject)
            .Add(panel => panel.SubjectRegistry, subject.Context.GetService<ISubjectRegistry>()));

    private IRenderedComponent<SubjectBrowser> RenderBrowser(string path)
    {
        _dialogProvider = Render<MudDialogProvider>();
        return Render<SubjectBrowser>(parameters => parameters.Add(browser => browser.Path, path));
    }
}
