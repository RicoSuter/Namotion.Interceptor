using Bunit;
using HomeBlaze.Components;
using HomeBlaze.Components.Editors;
using HomeBlaze.E2E.Tests.Models;
using HomeBlaze.Storage.Components.Files;
using HomeBlaze.Storage.Components.Models;
using Microsoft.AspNetCore.Components.Web;
using Namotion.Interceptor.Testing;

namespace HomeBlaze.E2E.Tests.Pages;

/// <summary>
/// What a viewer sees when the page or the device that is shown is removed, replaced or moved in the graph.
/// </summary>
public class PageOfRemovedSubjectTests
{
    private const string NotFound = "Subject not found at path";
    private const string UnsavedText = "# Unsaved title\n";

    [Fact]
    public async Task WhenTheShownPageIsRemoved_ThenItIsNotFoundAndCollectedWhileTheViewerStays()
    {
        // Arrange
        await using var context = await PageTestContext.StartAsync();
        await context.WriteFileAsync("Shown.md", "# Shown title\n\nText.\n");
        var page = context.OpenPage("Shown.md");
        Assert.Contains("Shown title", page.Markup);
        var removed = context.GetWeakReference("Shown.md");

        // Act
        await context.DeleteFileAsync("Shown.md");

        // Assert
        await WaitUntilRenderedAsync(page, $"{NotFound}: Shown.md");
        await AssertCollectedAsync(removed, context);
    }

    [Theory]
    [InlineData("View")]
    [InlineData("Split")]
    public async Task WhenTheShownPageIsReplacedByAFileOfTheSameName_ThenTheNewPageIsShownInTheSameModeAndTheOldOneIsCollected(string mode)
    {
        // Arrange
        await using var context = await PageTestContext.StartAsync();
        await context.WriteFileAsync("Shown.md", "# Old title\n");
        var page = context.OpenPage("Shown.md");
        if (mode == "Split")
        {
            await context.SelectEditModeAsync(page, mode);
            page.WaitForElement("textarea", TestTimeouts.Default);
        }

        var replaced = context.GetWeakReference("Shown.md");

        // Act: the storage notices the removal before the new file.
        await context.DeleteFileAsync("Shown.md");
        await context.WriteFileAsync("Shown.md", "# New title\n");

        // Assert
        await WaitUntilRenderedAsync(page, "New title");
        Assert.DoesNotContain("Old title", page.Markup);
        Assert.Equal(mode == "Split", page.FindAll("[data-testid=edit-splitter]").Count == 1);
        await AssertCollectedAsync(replaced, context);
    }

    [Fact]
    public async Task WhenThePathOfThePageLeadsToASubjectLater_ThenItIsShown()
    {
        // Arrange
        await using var context = await PageTestContext.StartAsync();
        var page = context.OpenPage("Later.md");
        Assert.Contains(NotFound, page.Markup);

        // Act
        await context.WriteFileAsync("Later.md", "# Later title\n");

        // Assert
        await WaitUntilRenderedAsync(page, "Later title");
    }

    [Fact]
    public async Task WhenOtherFilesAreAddedAndRemoved_ThenThePageDoesNotRender()
    {
        // Arrange
        await using var context = await PageTestContext.StartAsync();
        await context.WriteFileAsync("Shown.md", "# Shown title\n");
        var page = context.OpenPage("Shown.md");
        var title = page.FindComponent<PageTitle>();
        var renderCount = title.RenderCount;

        // Act
        await context.WriteFileAsync("Other.md", "# Other\n");
        await context.WaitUntilPathsAreRenderedAsync();
        await context.DeleteFileAsync("Other.md");
        await context.WaitUntilPathsAreRenderedAsync();

        // Assert
        Assert.Equal(renderCount, title.RenderCount);
    }

    [Fact]
    public async Task WhenTheTitleOfTheShownPageHasChangedOnceThePathsChange_ThenTheBrowserTabShowsIt()
    {
        // Arrange
        await using var context = await PageTestContext.StartAsync();
        await context.WriteFileAsync("Shown.md", "---\ntitle: Old title\n---\n");
        var page = context.OpenPage("Shown.md");
        var shown = context.Storage.Children["Shown.md"];
        Assert.Contains("Old title", context.GetBrowserTitle(page));

        // Act
        await context.WriteFileAsync("Shown.md", "---\ntitle: New title\n---\n");
        await context.WriteFileAsync("Other.md", "# Other\n");
        await context.WaitUntilPathsAreRenderedAsync();

        // Assert
        Assert.Same(shown, context.Storage.Children["Shown.md"]);
        Assert.Contains("New title", context.GetBrowserTitle(page));
    }

    [Theory]
    [InlineData("Shown.md")]
    [InlineData("Shown.json")]
    public async Task WhenTheFileIsGoneBeforeItsEditorReadsIt_ThenThePageIsNotFoundOnceTheStorageNotices(string name)
    {
        // Arrange
        await using var context = await PageTestContext.StartAsync();
        await context.WriteFileAsync(name, "[1]\n");
        var page = context.OpenPage(name);

        // Act
        File.Delete(context.GetFilePath(name));
        await context.SelectEditModeAsync(page, "Source");
        await context.Storage.ReconcileAsync();

        // Assert
        await WaitUntilRenderedAsync(page, NotFound);
        Assert.False(context.UnhandledException.IsCompleted);
    }

    [Theory]
    [InlineData("Shown.md")]
    [InlineData("Shown.json")]
    public async Task WhenTheTextOfTheFileIsNotLoaded_ThenASaveSaysSo(string name)
    {
        // Arrange
        await using var context = await PageTestContext.StartAsync();
        await context.WriteFileAsync(name, "[1]\n");
        var page = context.OpenPage(name);
        File.Delete(context.GetFilePath(name));
        await context.SelectEditModeAsync(page, "Source");

        // Act
        await context.ClickSaveAsync(page);

        // Assert
        Assert.EndsWith("is not loaded.", Assert.Single(context.GetMessages()));
    }

    [Theory]
    [InlineData("Shown.md")]
    [InlineData("Shown.json")]
    public async Task WhenTheEditorCannotReadTheFile_ThenAMessageSaysSo(string name)
    {
        // Arrange
        await using var context = await PageTestContext.StartAsync();
        await context.WriteFileAsync(name, "[1]\n");
        var page = context.OpenPage(name);
        await using var otherProgram = new FileStream(context.GetFilePath(name), FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        // Act
        await context.SelectEditModeAsync(page, "Source");

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => context.GetMessages().Count > 0 || context.UnhandledException.IsCompleted);
        Assert.False(context.UnhandledException.IsCompleted);
        Assert.StartsWith($"{name} could not be read.", Assert.Single(context.GetMessages()));
    }

    [Fact]
    public async Task WhenThePageWithUnsavedTextIsRemoved_ThenTheTextStaysAndSavingItWritesTheFileAgain()
    {
        // Arrange
        await using var context = await PageTestContext.StartAsync();
        await context.WriteFileAsync("Shown.md", "# Shown title\n");
        var page = context.OpenPage("Shown.md");
        await context.OpenEditorAsync(page, "# Shown title\n");
        await context.TypeTextAsync(page, UnsavedText);
        var removed = context.GetWeakReference("Shown.md");
        var wasNotFound = false;
        page.OnMarkupUpdated += (_, _) => wasNotFound |= page.Markup.Contains(NotFound);

        // Act
        await context.DeleteFileAsync("Shown.md");
        await context.WaitUntilPathsAreRenderedAsync();
        await context.ClickSaveAsync(page);

        // Another path changes before the storage has found the file.
        context.SetChild("Other", new PlainConfigurableSubject());
        await context.WaitUntilPathsAreRenderedAsync();
        await context.Storage.ReconcileAsync();

        // Assert
        Assert.Equal(UnsavedText, await File.ReadAllTextAsync(context.GetFilePath("Shown.md")));
        await AssertCollectedAsync(removed, context);
        page.WaitForElement("textarea", TestTimeouts.Default);
        Assert.False(wasNotFound);

        // Act & Assert: the page waits for the saved file only once.
        await context.DeleteFileAsync("Shown.md");
        await WaitUntilRenderedAsync(page, NotFound);
    }

    [Fact]
    public async Task WhenTheSaveOfARemovedPageFailsAndTheTextIsDiscarded_ThenThePageIsNotFoundAtOnce()
    {
        // Arrange
        await using var context = await PageTestContext.StartAsync();
        await context.WriteFileAsync("Shown.md", "# Shown title\n");
        var page = context.OpenPage("Shown.md");
        await context.OpenEditorAsync(page, "# Shown title\n");
        await context.TypeTextAsync(page, UnsavedText);
        await context.DeleteFileAsync("Shown.md");
        await context.WaitUntilPathsAreRenderedAsync();

        // Act
        Directory.Delete(Path.GetDirectoryName(context.GetFilePath("Shown.md"))!);
        await context.ClickSaveAsync(page);
        var editorCountAfterSave = page.FindAll("textarea").Count;
        var discarding = context.SelectEditModeAsync(page, "View");
        await context.ClickDialogButtonAsync("Discard");
        await discarding;

        // Assert
        Assert.StartsWith("Error saving configuration", Assert.Single(context.GetMessages()));
        Assert.Equal(1, editorCountAfterSave);
        Assert.Contains(NotFound, page.Markup);
    }

    [Fact]
    public async Task WhenTheUnsavedTextOfAReplacedPageIsSaved_ThenTheNewPageIsShownAtOnce()
    {
        // Arrange
        await using var context = await PageTestContext.StartAsync();
        await context.WriteFileAsync("Shown.md", "# Old title\n");
        var page = context.OpenPage("Shown.md");
        await context.OpenEditorAsync(page, "# Old title\n");
        await context.TypeTextAsync(page, UnsavedText);
        await context.DeleteFileAsync("Shown.md");

        // The text that is saved below, so that the save changes no path, which the page would follow as well.
        await context.WriteFileAsync("Shown.md", UnsavedText);
        await context.WaitUntilPathsAreRenderedAsync();

        // Act
        await context.ClickSaveAsync(page);

        // Assert
        Assert.Same(context.Storage.Children["Shown.md"], page.FindComponent<SubjectEditPanel>().Instance.Subject);
    }

    [Fact]
    public async Task WhenASavedPageIsFoundAndRemovedAgainWhileItsTextIsEdited_ThenItIsNotFoundOnceTheTextIsUndone()
    {
        // Arrange
        await using var context = await PageTestContext.StartAsync();
        await context.WriteFileAsync("Shown.md", "# Shown title\n");
        var page = context.OpenPage("Shown.md");
        await context.OpenEditorAsync(page, "# Shown title\n");
        await context.TypeTextAsync(page, UnsavedText);
        await context.DeleteFileAsync("Shown.md");
        await context.WaitUntilPathsAreRenderedAsync();
        await context.ClickSaveAsync(page);
        await context.TypeTextAsync(page, UnsavedText + "More\n");
        await context.Storage.ReconcileAsync();
        await context.WaitUntilPathsAreRenderedAsync();
        await context.DeleteFileAsync("Shown.md");
        await context.WaitUntilPathsAreRenderedAsync();

        // Act
        await context.TypeTextAsync(page, UnsavedText);

        // Assert
        Assert.Contains(NotFound, page.Markup);
    }

    [Fact]
    public async Task WhenTheModeChangesBeforeTheStorageFindsASavedPage_ThenThePageFollowsItsPathAgain()
    {
        // Arrange
        await using var context = await PageTestContext.StartAsync();
        await context.WriteFileAsync("Shown.md", "# Shown title\n");
        var page = context.OpenPage("Shown.md");
        await context.OpenEditorAsync(page, "# Shown title\n");
        await context.TypeTextAsync(page, UnsavedText);
        await context.DeleteFileAsync("Shown.md");
        await context.WaitUntilPathsAreRenderedAsync();
        await context.ClickSaveAsync(page);

        // The storage finds the file by itself after a second, so it is held until the page was read.
        var isStorageFree = context.HoldStorage();

        // Act
        await context.SelectEditModeAsync(page, "View");
        var markup = page.Markup;
        isStorageFree.SetResult();

        // Assert
        Assert.Contains(NotFound, markup);
    }

    [Fact]
    public async Task WhenThePageIsRemovedWhileItsSaveWaits_ThenItStaysUntilTheStorageFindsTheFileAgain()
    {
        // Arrange
        await using var context = await PageTestContext.StartAsync();
        await context.WriteFileAsync("Shown.md", "# Shown title\n");
        var page = context.OpenPage("Shown.md");
        await context.OpenEditorAsync(page, "# Shown title\n");
        await context.TypeTextAsync(page, UnsavedText);
        var isStorageFree = context.HoldStorage();
        File.Delete(context.GetFilePath("Shown.md"));

        // Act
        var removing = context.Storage.ReconcileAsync();
        var saving = context.ClickSaveAsync(page);
        isStorageFree.SetResult();
        await removing;
        await saving;
        await context.WaitUntilPathsAreRenderedAsync();

        // Assert
        Assert.DoesNotContain(NotFound, page.Markup);
        await context.Storage.ReconcileAsync();
        await context.WaitUntilPathsAreRenderedAsync();
        Assert.Same(context.Storage.Children["Shown.md"], page.FindComponent<SubjectEditPanel>().Instance.Subject);
    }

    [Fact]
    public async Task WhenThePageIsRemovedWhileItsSaveWaitsAndTheSaveFails_ThenThePageIsNotFoundAtOnce()
    {
        // Arrange
        await using var context = await PageTestContext.StartAsync();
        await context.WriteFileAsync("Shown.md", "# Shown title\n");
        var page = context.OpenPage("Shown.md");
        await context.OpenEditorAsync(page, "# Shown title\n");
        var isStorageFree = context.HoldStorage();

        // Act
        var saving = context.ClickSaveAsync(page);
        context.SetChild("Shown.md", null);
        await context.WaitUntilPathsAreRenderedAsync();
        context.Storage.Connection.Dispose();
        isStorageFree.SetResult();
        await saving;

        // Assert
        Assert.StartsWith("Error saving configuration", Assert.Single(context.GetMessages()));
        Assert.Contains(NotFound, page.Markup);
    }

    [Fact]
    public async Task WhenTheUnsavedTextOfARemovedPageIsUndone_ThenThePageIsNotFoundAtOnce()
    {
        // Arrange
        await using var context = await PageTestContext.StartAsync();
        await context.WriteFileAsync("Shown.md", "# Shown title\n");
        var page = context.OpenPage("Shown.md");
        await context.OpenEditorAsync(page, "# Shown title\n");
        await context.TypeTextAsync(page, UnsavedText);
        await context.DeleteFileAsync("Shown.md");
        await context.WaitUntilPathsAreRenderedAsync();

        // Act
        await context.TypeTextAsync(page, "# Shown title\n");

        // Assert
        Assert.Contains(NotFound, page.Markup);
    }

    [Fact]
    public async Task WhenTheUnsavedTextOfARemovedPageIsDiscarded_ThenThePageIsNotFoundAtOnceAndANewFileIsShown()
    {
        // Arrange
        await using var context = await PageTestContext.StartAsync();
        await context.WriteFileAsync("Shown.md", "# Old title\n");
        var page = context.OpenPage("Shown.md");
        await context.OpenEditorAsync(page, "# Old title\n");
        await context.TypeTextAsync(page, UnsavedText);
        await context.DeleteFileAsync("Shown.md");
        await context.WaitUntilPathsAreRenderedAsync();

        // Act: another mode with an editor, which would read the file again.
        var discarding = context.SelectEditModeAsync(page, "Split");
        await context.ClickDialogButtonAsync("Discard");
        await discarding;
        var isNotFound = page.Markup.Contains(NotFound);
        await context.WriteFileAsync("Shown.md", "# New title\n");

        // Assert
        Assert.True(isNotFound);
        await WaitUntilRenderedAsync(page, "New title");
    }

    [Fact]
    public async Task WhenThePageWithUnsavedTextIsReplaced_ThenTheTextStaysUntilItIsDiscarded()
    {
        // Arrange
        await using var context = await PageTestContext.StartAsync();
        await context.WriteFileAsync("Shown.md", "# Old title\n");
        var page = context.OpenPage("Shown.md");
        await context.OpenEditorAsync(page, "# Old title\n");
        await context.TypeTextAsync(page, UnsavedText);
        var editor = GetEditor(page);

        // Act
        await context.DeleteFileAsync("Shown.md");
        await context.WriteFileAsync("Shown.md", "# New title\n");
        await context.WaitUntilPathsAreRenderedAsync();
        var editorAfterReplacement = GetEditor(page);
        var discarding = context.SelectEditModeAsync(page, "View");
        await context.ClickDialogButtonAsync("Discard");
        await discarding;

        // Assert
        Assert.Same(editor, editorAfterReplacement);
        Assert.Contains("New title", page.Markup);
    }

    [Theory]
    [InlineData("Edit plain", "Save", true)]
    [InlineData("Edit Expression", "OK", true)]
    [InlineData("Create", "Create", false)]
    public async Task WhenThePageIsReplacedWhileADialogOfItsEditorIsOpen_ThenNothingIsWrittenAndTheEditorTextStays(string action, string confirm, bool hasUnsavedText)
    {
        // Arrange
        await using var context = await PageTestContext.StartAsync();
        var editing = await OpenEditorDialogAsync(context, action, hasUnsavedText);
        var setText = context.HoldSetText();

        // Act
        await ReplaceDialogPageAsync(context);
        await context.ClickDialogButtonAsync(confirm);
        await editing.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Empty(setText.Invocations);
        await AssertNothingIsWrittenAsync(context);
    }

    [Theory]
    [InlineData("Edit plain", "Save")]
    [InlineData("Edit Expression", "OK")]
    [InlineData("Create", "Create")]
    public async Task WhenThePageIsReplacedWhileTheEditorTakesTheResultOfADialog_ThenNothingIsWritten(string action, string confirm)
    {
        // Arrange
        await using var context = await PageTestContext.StartAsync();
        var editing = await OpenEditorDialogAsync(context, action, hasUnsavedText: true);
        var setText = context.HoldSetText();

        // Act
        await context.ClickDialogButtonAsync(confirm);
        await AsyncTestHelpers.WaitUntilAsync(() => setText.Invocations.Count == 1);
        await ReplaceDialogPageAsync(context);
        setText.SetVoidResult();
        await editing.WaitAsync(TestTimeouts.Default);

        // Assert
        await AssertNothingIsWrittenAsync(context);
    }

    [Fact]
    public async Task WhenThePageIsReplacedWhileTheCreateDialogIsOpenAndTheDialogIsCanceled_ThenThereIsNoMessage()
    {
        // Arrange
        await using var context = await PageTestContext.StartAsync();
        var editing = await OpenEditorDialogAsync(context, "Create", hasUnsavedText: true);

        // Act
        await ReplaceDialogPageAsync(context);
        await context.ClickDialogButtonAsync("Cancel");
        await editing.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Empty(context.GetMessages());
    }

    [Fact]
    public async Task WhenAShownDeviceIsReplaced_ThenTheNewOneIsShownAtOnce()
    {
        // Arrange
        await using var context = await PageTestContext.StartAsync();
        context.SetChild("Device", new PlainConfigurableSubject { Label = "Old label" });
        var page = context.OpenPage("Device");
        await context.SelectEditModeAsync(page, "Source");
        Assert.Contains("Old label", page.Markup);
        var wasNotFound = false;
        page.OnMarkupUpdated += (_, _) => wasNotFound |= page.Markup.Contains(NotFound);

        // Act: a device that connects again gets a new subject.
        context.SetChild("Device", new PlainConfigurableSubject { Label = "New label" });

        // Assert
        await WaitUntilRenderedAsync(page, "New label");
        Assert.False(wasNotFound);
    }

    [Fact]
    public async Task WhenUnsavedValuesOfAReplacedSubjectAreSaved_ThenTheSaveIsRefusedAndTheEditorStays()
    {
        // Arrange
        await using var context = await PageTestContext.StartAsync();
        var replaced = new GridLayout();
        context.SetChild("Grid", replaced);
        var page = context.OpenPage("Grid");
        await context.SelectEditModeAsync(page, "Source");
        await page.FindAll("input")[0].ChangeAsync("7");
        var editor = GetEditor(page);

        // Act
        context.SetChild("Grid", new GridLayout());
        await context.WaitUntilPathsAreRenderedAsync();
        await context.ClickSaveAsync(page);

        // Assert
        Assert.StartsWith("Not saved: this page was deleted or replaced.", Assert.Single(context.GetMessages()));
        Assert.Equal(2, replaced.Rows);
        Assert.Same(editor, GetEditor(page));
        Assert.Equal("7", page.FindAll("input")[0].GetAttribute("value"));
    }

    [Fact]
    public async Task WhenTheParentOfANestedSubjectIsReplacedRightBeforeTheSave_ThenTheSaveIsRefused()
    {
        // Arrange
        await using var context = await PageTestContext.StartAsync();
        var replaced = new NestedConfigurationChild { Label = "Old label" };
        context.SetChild("Device", new NestedConfigurationSubject { Child = replaced });
        var page = context.OpenPage("Device/Child");
        await context.SelectEditModeAsync(page, "Source");
        await page.FindAll("input").Single(input => input.GetAttribute("value") == "Old label").ChangeAsync("Unsaved label");

        // Act: the page is busy with the click before it can follow its path.
        await page.InvokeAsync(() =>
        {
            Task.Run(() => context.SetChild("Device", new NestedConfigurationSubject { Child = new NestedConfigurationChild() })).Wait(TestTimeouts.Default);
            return context.ClickSaveAsync(page);
        });

        // Assert
        Assert.StartsWith("Not saved: this page was deleted or replaced.", Assert.Single(context.GetMessages()));
        Assert.Equal("Old label", replaced.Label);
    }

    [Fact]
    public async Task WhenTheShownSubjectMovesToAnotherPath_ThenThePageKeepsShowingIt()
    {
        // Arrange
        await using var context = await PageTestContext.StartAsync();
        var first = new PlainConfigurableSubject { Label = "First label" };
        var second = new PlainConfigurableSubject { Label = "Second label" };
        context.SetChild("First", first);
        context.SetChild("Second", second);
        var page = context.OpenPage("First");
        await context.SelectEditModeAsync(page, "Source");

        // Act: in two writes, so that the subject never leaves the graph.
        context.SetChild("Moved", first);
        context.SetChild("First", second);
        await context.WaitUntilPathsAreRenderedAsync();

        // Assert
        Assert.Contains("First label", page.Markup);
    }

    // Opens a page with a block and an expression in the text editor, and a dialog of the editor for one of them. Returns the
    // task of the editor, which ends after the dialog.
    private static async Task<Task> OpenEditorDialogAsync(PageTestContext context, string action, bool hasUnsavedText)
    {
        const string content = ":: HomeBlaze.E2E.Tests.Models.PlainConfigurableSubject#plain Label=Old\n::\n\n{{ plain/Label }}\n";
        await context.WriteFileAsync("Shown.md", content);
        var page = context.OpenPage("Shown.md");
        await context.OpenEditorAsync(page, content);
        if (hasUnsavedText)
        {
            await context.TypeTextAsync(page, content + UnsavedText);
        }

        // A text area has no cursor that enters a region, as the code editor has.
        var editor = page.FindComponent<MarkdownSourceEditor>().Instance;
        var regionType = action == "Edit Expression" ? DecorationRegionType.Expression : DecorationRegionType.SubjectBlock;
        var region = editor.Regions.Single(region => region.Type == regionType);
        await page.InvokeAsync(() => editor.ActiveRegionChanged.InvokeAsync(region));

        var editing = page.Find($"button[title='{action}']").ClickAsync();
        if (action == "Create")
        {
            await context.ClickDialogButtonAsync("Plain configurable");
        }

        return editing;
    }

    private static async Task ReplaceDialogPageAsync(PageTestContext context)
    {
        await context.DeleteFileAsync("Shown.md");
        await context.WriteFileAsync("Shown.md", "# New title\n");
        await context.WaitUntilPathsAreRenderedAsync();
    }

    private static async Task AssertNothingIsWrittenAsync(PageTestContext context)
    {
        Assert.Equal("# New title\n", await File.ReadAllTextAsync(context.GetFilePath("Shown.md")));
        Assert.Contains("The page was deleted or replaced while the dialog was open, so nothing was written to it.", context.GetMessages());
    }

    private static object? GetEditor(IRenderedComponent<Components.Pages.Pages> page) =>
        page.FindComponent<SubjectEditPanel>().Instance.EditComponent;

    private static Task WaitUntilRenderedAsync(IRenderedComponent<Components.Pages.Pages> page, string text) =>
        AsyncTestHelpers.WaitUntilAsync(() => page.Markup.Contains(text), () => $"The page does not show '{text}' but: {page.Markup}");

    private static Task AssertCollectedAsync(WeakReference reference, PageTestContext context) =>
        AsyncTestHelpers.WaitUntilAsync(
            () =>
            {
                context.RenderAnotherComponent();
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                return !reference.IsAlive;
            },
            message: "The subject that is no longer shown is still in memory");
}
