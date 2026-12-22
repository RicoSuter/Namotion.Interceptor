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
        await using var server = new LoopbackJsonServer("""{"meter":{"power":57,"phases":[20,17,21]}}""");
        var name = $"Http{Guid.NewGuid():N}";
        var page = await _fixture.CreatePageAsync();
        await page.GotoAsync($"{_fixture.ServerAddress}browser");
        await page.WaitUntilInteractiveAsync();
        try
        {
            // Act
            var dialog = await AddSourceAsync(page, name, server.Url, "\"power\": 57");
            await dialog.GetByTestId("virtual-tab-properties").ClickAsync();

            await dialog.GetByTestId("virtual-add-property").ClickAsync();
            var nameInput = dialog.GetByTestId("virtual-name");
            await Assertions.Expect(nameInput).ToHaveValueAsync("Property", new() { Timeout = Timeout });
            await nameInput.FillAsync("Power");
            await dialog.GetByTestId("http-json-query").FillAsync("$.meter.power");
            await Assertions.Expect(dialog.GetByTestId("http-json-value")).ToHaveTextAsync("Value: 57", new() { Timeout = Timeout });

            await dialog.GetByTestId("virtual-add-property").ClickAsync();
            await Assertions.Expect(nameInput).ToHaveValueAsync("Property", new() { Timeout = Timeout });
            await nameInput.FillAsync("PhaseSum");
            await dialog.GetByTestId("http-json-query").FillAsync("$.meter.phases[*]");
            await Assertions.Expect(dialog.GetByTestId("http-json-error"))
                .ToHaveTextAsync("The query finds 3 values; set aggregate to combine them.", new() { Timeout = Timeout });
            await dialog.GetByLabel("Aggregate", new() { Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Option, new() { Name = "Sum", Exact = true }).ClickAsync();
            await Assertions.Expect(dialog.GetByTestId("http-json-value")).ToHaveTextAsync("Value: 58", new() { Timeout = Timeout });
            await CreateAsync(page, dialog);

            // Assert
            var file = await ReadStoredFileAsync(name);
            Assert.Contains("\"json\": \"$.meter.power\"", file);
            Assert.Contains("\"aggregate\": \"Sum\"", file);
            Assert.Contains($"\"url\": \"{server.Url}\"", file);
            await WaitForValueAsync($"/{name}/Power", 57m, "The JSON property did not get the value of the answer");
            await WaitForValueAsync($"/{name}/PhaseSum", 58m, "The JSON property with an aggregate did not get the sum of the answer");
        }
        finally
        {
            await _fixture.DeleteStoredSubjectByNameAsync(name);
        }
    }

    [Fact]
    public async Task WhenAnHttpSubjectIsCreatedWithADictionary_ThenItsChildrenHaveTheValuesAndItOpensAgainUnchanged()
    {
        // Arrange
        await using var server = new LoopbackJsonServer("""{"channels":[{"id":15,"snr":38},{"id":1,"snr":40}]}""");
        var name = $"Http{Guid.NewGuid():N}";
        var page = await _fixture.CreatePageAsync();
        await page.GotoAsync($"{_fixture.ServerAddress}browser");
        await page.WaitUntilInteractiveAsync();
        try
        {
            // Act
            var dialog = await AddSourceAsync(page, name, server.Url, "\"snr\": 38");
            await dialog.GetByTestId("virtual-tab-properties").ClickAsync();

            // The added dictionary is selected, so its form shows the suggested name once the click has been handled.
            await dialog.GetByTestId("virtual-add-dictionary").ClickAsync();
            var nameInput = dialog.GetByTestId("virtual-name");
            await Assertions.Expect(nameInput).ToHaveValueAsync("Dictionary", new() { Timeout = Timeout });
            await nameInput.FillAsync("Channels");
            await dialog.GetByTestId("http-json-query").FillAsync("$.channels[*]");
            await dialog.GetByTestId("http-dictionary-key").FillAsync("$.id");
            await Assertions.Expect(dialog.GetByTestId("http-dictionary-preview")).ToHaveTextAsync("2 items: 15, 1", new() { Timeout = Timeout });

            await dialog.Locator("[data-testid='virtual-entry-Channels[*]/Value'] > .mud-treeview-item-content").ClickAsync();
            await Assertions.Expect(nameInput).ToHaveValueAsync("Value", new() { Timeout = Timeout });
            await nameInput.FillAsync("Snr");
            await dialog.GetByTestId("http-json-query").FillAsync("$.snr");
            await Assertions.Expect(dialog.GetByTestId("http-json-value")).ToHaveTextAsync("Value: 38", new() { Timeout = Timeout });
            await CreateAsync(page, dialog);

            // Assert
            var file = await ReadStoredFileAsync(name);
            Assert.Contains("\"key\": \"$.id\"", file);
            await WaitForValueAsync($"/{name}/Channels[15]/Snr", 38m, "The item entry of the child did not get the value of its item");
            await WaitForValueAsync($"/{name}/Channels[1]/Snr", 40m, "The item entry of the child did not get the value of its item");

            var browser = await SubjectBrowserPage.OpenAsync(_fixture, name);
            await browser.Locator("#scrollContainer [data-testid='subject-pane']").Last.GetByTestId("edit-subject-button").ClickAsync();
            var editDialog = browser.Locator(".mud-dialog");
            await editDialog.GetByTestId("virtual-tab-properties").ClickAsync();
            await editDialog.Locator("[data-testid='virtual-entry-Channels'] > .mud-treeview-item-content").ClickAsync();
            await Assertions.Expect(editDialog.GetByTestId("http-dictionary-key")).ToHaveValueAsync("$.id", new() { Timeout = Timeout });
            await Assertions.Expect(editDialog.GetByTestId("http-json-query")).ToHaveValueAsync("$.channels[*]", new() { Timeout = Timeout });
            await editDialog.Locator("[data-testid='virtual-entry-Channels[*]/Snr'] > .mud-treeview-item-content").ClickAsync();
            await Assertions.Expect(editDialog.GetByTestId("virtual-name")).ToHaveValueAsync("Snr", new() { Timeout = Timeout });
            await Assertions.Expect(editDialog.GetByTestId("http-json-query")).ToHaveValueAsync("$.snr", new() { Timeout = Timeout });
        }
        finally
        {
            await _fixture.DeleteStoredSubjectByNameAsync(name);
        }
    }

    // Opens the create dialog for an HTTP subject, adds a source on the Sources tab with the URL and fetches it until the answer shows the text.
    private static async Task<ILocator> AddSourceAsync(IPage page, string name, string url, string answerText)
    {
        await page.Locator("#scrollContainer button:has-text('Create')").First.ClickAsync();
        await SubjectSetupDialogTests.PickTypeAsync(page, "httpsubject");
        await page.GetByTestId("create-name-input").FillAsync(name);
        var dialog = SubjectSetupDialogTests.Dialog(page);
        await Assertions.Expect(dialog.GetByTestId("virtual-editor")).ToBeVisibleAsync(new() { Timeout = Timeout });
        await dialog.GetByTestId("virtual-tab-sources").ClickAsync();
        await dialog.GetByTestId("http-add-source").ClickAsync();

        // The added source is selected, so its form shows the suggested name once the click has been handled.
        await Assertions.Expect(dialog.GetByTestId("http-source-name")).ToHaveValueAsync("Source", new() { Timeout = Timeout });
        await dialog.GetByTestId("http-source-url").FillAsync(url);
        await dialog.GetByTestId("http-fetch").ClickAsync();
        await Assertions.Expect(dialog.GetByTestId("http-answer")).ToContainTextAsync(answerText, new() { Timeout = Timeout });
        return dialog;
    }

    private static async Task CreateAsync(IPage page, ILocator dialog)
    {
        await Assertions.Expect(SubjectSetupDialogTests.CreateButton(page)).ToBeEnabledAsync(new() { Timeout = Timeout });
        await SubjectSetupDialogTests.CreateButton(page).ClickAsync();
        await Assertions.Expect(dialog).Not.ToBeVisibleAsync(new() { Timeout = Timeout });
    }

    private async Task<string> ReadStoredFileAsync(string name)
    {
        var filePath = _fixture.GetPagePath($"{name}.json");
        await AsyncTestHelpers.WaitUntilAsync(() => File.Exists(filePath), timeout: TestTimeouts.Default, message: "The HTTP subject file was not written");
        return await _fixture.ReadFileAsync(filePath);
    }

    private async Task WaitForValueAsync(string path, decimal expected, string message)
    {
        var resolver = _fixture.ServerServices.GetRequiredService<SubjectPathResolver>();
        var root = _fixture.ServerServices.GetRequiredService<RootManager>().Root!;
        await AsyncTestHelpers.WaitUntilAsync(
            () => VirtualExpression.ResolveProperty(resolver, path, root)?.GetValue() is decimal value && value == expected,
            timeout: TestTimeouts.Default,
            message: message);
    }
}
