using HomeBlaze.E2E.Tests.Infrastructure;
using HomeBlaze.Services;
using HomeBlaze.Virtual.Runtime;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Namotion.Interceptor.Testing;

namespace HomeBlaze.E2E.Tests;

/// <summary>
/// E2E tests for the editor of an HTTP subject: a subject created in the create dialog is stored and reads its properties
/// from the JSON of its source.
/// </summary>
[Collection(nameof(PlaywrightCollection))]
[Trait("Category", "Integration")]
public class HttpSubjectEditorTests
{
    private const int Timeout = 30000;

    private readonly PlaywrightFixture _fixture;

    public HttpSubjectEditorTests(PlaywrightFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task WhenAnHttpSubjectIsCreatedWithAJsonEntry_ThenItsPropertyHasTheValue()
    {
        // Arrange
        await using var server = new LoopbackJsonServer("""{"meter":{"power":57}}""");
        var name = $"Http{Guid.NewGuid():N}";
        var page = await _fixture.CreatePageAsync();
        await page.GotoAsync($"{_fixture.ServerAddress}browser");
        await page.WaitUntilInteractiveAsync();
        try
        {
            // Act
            await page.Locator("#scrollContainer button:has-text('Create')").First.ClickAsync();
            await SubjectSetupDialogTests.PickTypeAsync(page, "httpsubject");
            await page.GetByTestId("create-name-input").FillAsync(name);
            var dialog = SubjectSetupDialogTests.Dialog(page);
            await Assertions.Expect(dialog.GetByTestId("virtual-editor")).ToBeVisibleAsync(new() { Timeout = Timeout });
            await dialog.GetByTestId("http-add-source").ClickAsync();

            // The added source is selected, so its form shows the suggested name once the click has been handled.
            await Assertions.Expect(dialog.GetByTestId("http-source-name")).ToHaveValueAsync("Source", new() { Timeout = Timeout });
            await dialog.GetByTestId("http-source-url").FillAsync(server.Url);
            await dialog.GetByTestId("http-fetch").ClickAsync();
            await Assertions.Expect(dialog.GetByTestId("http-answer")).ToContainTextAsync("\"power\": 57", new() { Timeout = Timeout });

            await dialog.GetByTestId("virtual-add-property").ClickAsync();
            var nameInput = dialog.GetByTestId("virtual-name");
            await Assertions.Expect(nameInput).ToHaveValueAsync("Property", new() { Timeout = Timeout });
            await nameInput.FillAsync("Power");
            await dialog.GetByTestId("http-json-query").FillAsync("meter.power");
            await dialog.GetByTestId("http-fetch").ClickAsync();
            await Assertions.Expect(dialog.GetByTestId("http-json-value")).ToHaveTextAsync("Value: 57", new() { Timeout = Timeout });
            await Assertions.Expect(SubjectSetupDialogTests.CreateButton(page)).ToBeEnabledAsync(new() { Timeout = Timeout });
            await SubjectSetupDialogTests.CreateButton(page).ClickAsync();
            await Assertions.Expect(dialog).Not.ToBeVisibleAsync(new() { Timeout = Timeout });

            // Assert
            var filePath = _fixture.GetPagePath($"{name}.json");
            await AsyncTestHelpers.WaitUntilAsync(() => File.Exists(filePath), timeout: TimeSpan.FromSeconds(30), message: "The HTTP subject file was not written");
            var file = await _fixture.ReadFileAsync(filePath);
            Assert.Contains("\"json\": \"meter.power\"", file);
            Assert.Contains($"\"url\": \"{server.Url}\"", file);

            var resolver = _fixture.ServerServices.GetRequiredService<SubjectPathResolver>();
            var root = _fixture.ServerServices.GetRequiredService<RootManager>().Root!;
            await AsyncTestHelpers.WaitUntilAsync(
                () => VirtualExpression.ResolveProperty(resolver, $"/{name}/Power", root)?.GetValue() is decimal value && value == 57m,
                timeout: TimeSpan.FromSeconds(30),
                message: "The JSON property did not get the value of the answer");
        }
        finally
        {
            await _fixture.DeleteStoredSubjectByNameAsync(name);
        }
    }

    [Fact]
    public async Task WhenAnHttpSubjectIsCreatedWithAList_ThenItsChildrenHaveTheValuesAndItOpensAgainUnchanged()
    {
        // Arrange
        await using var server = new LoopbackJsonServer("""{"channels":[{"id":1,"snr":40},{"id":15,"snr":38}]}""");
        var name = $"Http{Guid.NewGuid():N}";
        var page = await _fixture.CreatePageAsync();
        await page.GotoAsync($"{_fixture.ServerAddress}browser");
        await page.WaitUntilInteractiveAsync();
        try
        {
            // Act
            await page.Locator("#scrollContainer button:has-text('Create')").First.ClickAsync();
            await SubjectSetupDialogTests.PickTypeAsync(page, "httpsubject");
            await page.GetByTestId("create-name-input").FillAsync(name);
            var dialog = SubjectSetupDialogTests.Dialog(page);
            await Assertions.Expect(dialog.GetByTestId("virtual-editor")).ToBeVisibleAsync(new() { Timeout = Timeout });
            await dialog.GetByTestId("http-add-source").ClickAsync();
            await Assertions.Expect(dialog.GetByTestId("http-source-name")).ToHaveValueAsync("Source", new() { Timeout = Timeout });
            await dialog.GetByTestId("http-source-url").FillAsync(server.Url);
            await dialog.GetByTestId("http-fetch").ClickAsync();
            await Assertions.Expect(dialog.GetByTestId("http-answer")).ToContainTextAsync("\"snr\": 38", new() { Timeout = Timeout });

            // The added list is selected, so its form shows the suggested name once the click has been handled.
            await dialog.GetByTestId("virtual-add-list").ClickAsync();
            var nameInput = dialog.GetByTestId("virtual-name");
            await Assertions.Expect(nameInput).ToHaveValueAsync("List", new() { Timeout = Timeout });
            await dialog.GetByTestId("http-json-query").FillAsync("channels");
            await dialog.GetByTestId("http-list-key").FillAsync("id");
            await Assertions.Expect(dialog.GetByTestId("http-list-preview")).ToContainTextAsync("2 items: 1, 15", new() { Timeout = Timeout });

            await dialog.Locator("[data-testid='virtual-entry-List[*]/Value'] > .mud-treeview-item-content").ClickAsync();
            await Assertions.Expect(nameInput).ToHaveValueAsync("Value", new() { Timeout = Timeout });
            await nameInput.FillAsync("Snr");
            await dialog.GetByTestId("http-json-query").FillAsync("snr");
            await dialog.GetByTestId("http-fetch").ClickAsync();
            await Assertions.Expect(dialog.GetByTestId("http-json-value")).ToHaveTextAsync("Value: 40", new() { Timeout = Timeout });
            await Assertions.Expect(SubjectSetupDialogTests.CreateButton(page)).ToBeEnabledAsync(new() { Timeout = Timeout });
            await SubjectSetupDialogTests.CreateButton(page).ClickAsync();
            await Assertions.Expect(dialog).Not.ToBeVisibleAsync(new() { Timeout = Timeout });

            // Assert
            var filePath = _fixture.GetPagePath($"{name}.json");
            await AsyncTestHelpers.WaitUntilAsync(() => File.Exists(filePath), timeout: TimeSpan.FromSeconds(30), message: "The HTTP subject file was not written");
            var file = await _fixture.ReadFileAsync(filePath);
            Assert.Contains("\"key\": \"id\"", file);

            var resolver = _fixture.ServerServices.GetRequiredService<SubjectPathResolver>();
            var root = _fixture.ServerServices.GetRequiredService<RootManager>().Root!;
            await AsyncTestHelpers.WaitUntilAsync(
                () => VirtualExpression.ResolveProperty(resolver, $"/{name}/List[15]/Snr", root)?.GetValue() is decimal value && value == 38m,
                timeout: TimeSpan.FromSeconds(30),
                message: "The item entry of the child did not get the value of its item");

            var browser = await SubjectBrowserPage.OpenAsync(_fixture, name);
            await browser.Locator("#scrollContainer [data-testid='subject-pane']").Last.GetByTestId("edit-subject-button").ClickAsync();
            var editDialog = browser.Locator(".mud-dialog");
            await editDialog.Locator("[data-testid='virtual-entry-List'] > .mud-treeview-item-content").ClickAsync();
            await Assertions.Expect(editDialog.GetByTestId("http-list-key")).ToHaveValueAsync("id", new() { Timeout = Timeout });
            await Assertions.Expect(editDialog.GetByTestId("http-json-query")).ToHaveValueAsync("channels", new() { Timeout = Timeout });
            await editDialog.Locator("[data-testid='virtual-entry-List[*]/Snr'] > .mud-treeview-item-content").ClickAsync();
            await Assertions.Expect(editDialog.GetByTestId("virtual-name")).ToHaveValueAsync("Snr", new() { Timeout = Timeout });
            await Assertions.Expect(editDialog.GetByTestId("http-json-query")).ToHaveValueAsync("snr", new() { Timeout = Timeout });
        }
        finally
        {
            await _fixture.DeleteStoredSubjectByNameAsync(name);
        }
    }
}
