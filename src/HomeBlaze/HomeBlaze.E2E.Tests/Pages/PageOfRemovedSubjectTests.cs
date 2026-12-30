using Bunit;
using HomeBlaze.Components.Editors;
using HomeBlaze.E2E.Tests.Models;
using Microsoft.AspNetCore.Components.Web;
using Namotion.Interceptor.Testing;

namespace HomeBlaze.E2E.Tests.Pages;

/// <summary>
/// What a viewer sees when the page or the device that is shown is removed, replaced or moved in the graph.
/// </summary>
public class PageOfRemovedSubjectTests
{
    private const string NotFound = "Subject not found at path";

    // Longer than a page waits for a removed subject to come back.
    private static readonly TimeSpan LongTime = TimeSpan.FromMinutes(1);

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
        await WaitUntilRenderedAsync(page, NotFound, context);
        await AssertCollectedAsync(removed, context);
        Assert.Contains($"{NotFound}: Shown.md", page.Markup);
    }

    [Theory]
    [InlineData("View")]
    [InlineData("Split")]
    [InlineData("Source")]
    public async Task WhenTheShownPageIsReplacedByAFileOfTheSameName_ThenTheNewPageIsShownInTheSameModeAndTheOldOneIsCollected(string mode)
    {
        // Arrange
        await using var context = await PageTestContext.StartAsync();
        await context.WriteFileAsync("Shown.md", "# Old title\n");
        var page = context.OpenPage("Shown.md");
        if (mode != "View")
        {
            await context.SelectEditModeAsync(page, mode);
            page.WaitForElement("textarea", TestTimeouts.Default);
        }

        var replaced = context.GetWeakReference("Shown.md");
        var wasNotFound = false;
        page.OnMarkupUpdated += (_, _) => wasNotFound |= page.Markup.Contains(NotFound);

        // Act: the storage notices the removal before the new file.
        await context.DeleteFileAsync("Shown.md");
        await context.WriteFileAsync("Shown.md", "# New title\n");

        // Assert
        await WaitUntilRenderedAsync(page, "New title");
        Assert.DoesNotContain("Old title", page.Markup);
        Assert.Equal(mode == "Split", page.FindAll("[data-testid=edit-splitter]").Count == 1);
        Assert.Equal(mode != "View", page.FindAll("[data-testid=editor-bar]").Count == 1);
        Assert.False(wasNotFound);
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
    public async Task WhenTheFileOfTheShownPageChanges_ThenTheEditorStaysTheSame()
    {
        // Arrange
        await using var context = await PageTestContext.StartAsync();
        await context.WriteFileAsync("Shown.md", "# Old title\n");
        var page = context.OpenPage("Shown.md");
        await context.SelectEditModeAsync(page, "Split");
        page.WaitForElement("textarea", TestTimeouts.Default);
        var editor = page.FindComponent<SubjectEditPanel>().Instance.EditComponent;

        // Act
        await context.WriteFileAsync("Shown.md", "# New title\n");

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => page.Find(".page-split-preview").TextContent.Contains("New title"));
        Assert.Same(editor, page.FindComponent<SubjectEditPanel>().Instance.EditComponent);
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
        for (var i = 0; i < 5; i++)
        {
            await context.WriteFileAsync($"Other{i}.md", $"# Other {i}\n");
            await context.WaitUntilPathsAreRenderedAsync();
        }

        await context.DeleteFileAsync("Other0.md");
        await context.WaitUntilPathsAreRenderedAsync();

        // Assert
        Assert.Equal(renderCount, title.RenderCount);
    }

    [Fact]
    public async Task WhenThePageWithUnsavedTextIsRemoved_ThenTheTextStaysAndSavingItWritesTheFileAgain()
    {
        // Arrange
        await using var context = await PageTestContext.StartAsync();
        await context.WriteFileAsync("Shown.md", "# Shown title\n");
        var page = context.OpenPage("Shown.md");
        await context.TypeUnsavedTextAsync(page);
        var removed = context.GetWeakReference("Shown.md");
        var wasNotFound = false;
        page.OnMarkupUpdated += (_, _) => wasNotFound |= page.Markup.Contains(NotFound);

        // Act
        await context.DeleteFileAsync("Shown.md");
        await context.WaitUntilPathsAreRenderedAsync();
        context.Time.Advance(LongTime);
        var editorCountAfterRemoval = page.FindAll("textarea").Count;
        await page.Find("[data-testid=save-button] button").ClickAsync();
        await context.Storage.ReconcileAsync();

        // Assert
        Assert.Equal(1, editorCountAfterRemoval);
        Assert.Equal(PageTestContext.EditorText, await File.ReadAllTextAsync(context.GetFilePath("Shown.md")));
        await AssertCollectedAsync(removed, context);
        Assert.Single(page.FindAll("textarea"));
        Assert.False(wasNotFound);
    }

    [Fact]
    public async Task WhenTheUnsavedTextOfARemovedPageIsDiscarded_ThenThePageIsNotFoundAtOnce()
    {
        // Arrange
        await using var context = await PageTestContext.StartAsync();
        await context.WriteFileAsync("Shown.md", "# Shown title\n");
        var page = context.OpenPage("Shown.md");
        await context.TypeUnsavedTextAsync(page);
        await context.DeleteFileAsync("Shown.md");
        await context.WaitUntilPathsAreRenderedAsync();

        // Act: another mode with an editor, which would read the file again.
        var discarding = context.SelectEditModeAsync(page, "Split");
        await context.ClickDialogButtonAsync("Discard");
        await discarding;

        // Assert
        Assert.Contains(NotFound, page.Markup);
    }

    [Theory]
    [InlineData("View")]
    [InlineData("Split")]
    public async Task WhenThePageWithUnsavedTextIsReplaced_ThenTheTextStaysUntilItIsDiscarded(string mode)
    {
        // Arrange
        await using var context = await PageTestContext.StartAsync();
        await context.WriteFileAsync("Shown.md", "# Old title\n");
        var page = context.OpenPage("Shown.md");
        await context.TypeUnsavedTextAsync(page);
        var editor = page.FindComponent<SubjectEditPanel>().Instance.EditComponent;

        // Act
        await context.DeleteFileAsync("Shown.md");
        await context.WriteFileAsync("Shown.md", "# New title\n");
        await context.WaitUntilPathsAreRenderedAsync();
        context.Time.Advance(LongTime);
        var editorAfterReplacement = page.FindComponent<SubjectEditPanel>().Instance.EditComponent;
        var discarding = context.SelectEditModeAsync(page, mode);
        await context.ClickDialogButtonAsync("Discard");
        await discarding;

        // Assert
        Assert.Same(editor, editorAfterReplacement);
        await WaitUntilRenderedAsync(page, "New title");
    }

    [Fact]
    public async Task WhenAShownDeviceIsReplacedAndRemoved_ThenThePageFollows()
    {
        // Arrange
        await using var context = await PageTestContext.StartAsync();
        context.SetChild("Device", new PlainConfigurableSubject { Label = "Old label" });
        var page = context.OpenPage("Device");
        await context.SelectEditModeAsync(page, "Source");
        Assert.Contains("Old label", page.Markup);
        var wasNotFound = false;
        page.OnMarkupUpdated += (_, _) => wasNotFound |= page.Markup.Contains(NotFound);

        // Act & Assert: a device that connects again gets a new subject.
        context.SetChild("Device", new PlainConfigurableSubject { Label = "New label" });
        await WaitUntilRenderedAsync(page, "New label");
        Assert.False(wasNotFound);

        // Act & Assert
        context.SetChild("Device", null);
        await WaitUntilRenderedAsync(page, NotFound, context);
    }

    [Fact]
    public async Task WhenADeviceWithUnsavedValuesIsReplaced_ThenItsFormStays()
    {
        // Arrange
        await using var context = await PageTestContext.StartAsync();
        context.SetChild("Device", new PlainConfigurableSubject { Label = "Old label" });
        var page = context.OpenPage("Device");
        await context.SelectEditModeAsync(page, "Source");
        await page.FindAll("input").Single(input => input.GetAttribute("value") == "Old label").ChangeAsync("Unsaved label");

        // Act
        context.SetChild("Device", new PlainConfigurableSubject { Label = "New label" });
        await context.WaitUntilPathsAreRenderedAsync();

        // Assert
        Assert.Contains("Unsaved label", page.Markup);
        Assert.DoesNotContain("New label", page.Markup);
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
        context.Time.Advance(LongTime);

        // Assert
        Assert.Contains("First label", page.Markup);
    }

    // The clock advances with each look, because the page can start to wait at any time. Without a context it stands still.
    private static Task WaitUntilRenderedAsync(IRenderedComponent<Components.Pages.Pages> page, string text, PageTestContext? context = null) =>
        AsyncTestHelpers.WaitUntilAsync(
            () =>
            {
                context?.Time.Advance(LongTime);
                return page.Markup.Contains(text);
            },
            () => $"The page does not show '{text}' but: {page.Markup}");

    private static Task AssertCollectedAsync(WeakReference reference, PageTestContext context) =>
        AsyncTestHelpers.WaitUntilAsync(
            () =>
            {
                context.Time.Advance(LongTime);
                context.RenderAnotherComponent();
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                return !reference.IsAlive;
            },
            message: "The subject that is no longer shown is still in memory");
}
