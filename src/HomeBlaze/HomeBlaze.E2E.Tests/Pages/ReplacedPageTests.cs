using HomeBlaze.E2E.Tests.Infrastructure;
using Microsoft.Playwright;

namespace HomeBlaze.E2E.Tests.Pages;

/// <summary>
/// E2E test for a page whose file is removed and written again while it is open, which <see cref="PageOfRemovedSubjectTests"/>
/// covers without a browser and its code editor.
/// </summary>
[Collection(nameof(PlaywrightCollection))]
[Trait("Category", "Integration")]
public class ReplacedPageTests
{
    private const int Timeout = 30000;
    private const string PageName = "ReplacedPage.md";

    private readonly PlaywrightFixture _fixture;

    public ReplacedPageTests(PlaywrightFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task WhenThePageInTheSplitEditorIsReplacedAndRemoved_ThenTheEditorShowsTheNewTextAndThenThePageIsNotFound()
    {
        // Arrange
        await WritePageAsync("# Old title\n\nOld paragraph.\n");
        var page = await _fixture.CreatePageAsync();
        await page.GotoAsync($"{_fixture.ServerAddress}pages/Demo/{PageName}");
        await page.WaitForLoadStateAsync(LoadState.DOMContentLoaded);
        await page.WaitUntilInteractiveAsync(Timeout);
        await page.SelectEditModeAsync("Split");
        var editor = page.Locator(".monaco-editor .view-lines");
        await Assertions.Expect(editor).ToContainTextAsync("Old paragraph.", new() { Timeout = Timeout });

        // Act: a pass of the storage between the two finds the file gone, so the page gets a new subject.
        await DeletePageAsync();
        await WritePageAsync("# New title\n\nNew paragraph.\n");

        // Assert
        await Assertions.Expect(editor).ToContainTextAsync("New paragraph.", new() { Timeout = Timeout });
        await Assertions.Expect(page.Locator(".page-split-preview")).ToContainTextAsync("New paragraph.", new() { Timeout = Timeout });

        // Act
        await DeletePageAsync();

        // Assert
        await Assertions.Expect(page.GetByText("Subject not found at path")).ToBeVisibleAsync(new() { Timeout = Timeout });
        await Assertions.Expect(page.Locator("#blazor-error-ui")).ToBeHiddenAsync(new() { Timeout = Timeout });
    }

    private async Task WritePageAsync(string content)
    {
        await File.WriteAllTextAsync(_fixture.GetDemoPagePath(PageName), content);
        await _fixture.ReconcileStorageAsync();
    }

    private async Task DeletePageAsync()
    {
        File.Delete(_fixture.GetDemoPagePath(PageName));
        await _fixture.ReconcileStorageAsync();
    }
}
