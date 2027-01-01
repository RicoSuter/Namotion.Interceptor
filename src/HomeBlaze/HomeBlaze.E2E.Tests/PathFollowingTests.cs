using HomeBlaze.E2E.Tests.Infrastructure;
using HomeBlaze.E2E.Tests.TestSubjects;
using HomeBlaze.Samples;
using HomeBlaze.Services;
using HomeBlaze.Storage.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Namotion.Interceptor;

namespace HomeBlaze.E2E.Tests;

/// <summary>
/// E2E tests for views that follow the subject at their path: one that appears there after the view opened, or that the
/// storage replaces with another subject. Keys that hold a space and an escape sequence must be unescaped exactly once.
/// </summary>
[Collection(nameof(PlaywrightCollection))]
[Trait("Category", "Integration")]
public class PathFollowingTests
{
    private const int PageLoadTimeout = 30000;

    private readonly PlaywrightFixture _fixture;

    public PathFollowingTests(PlaywrightFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task WhenSubjectAtPagePathIsAdded_ThenPageShowsItWithoutNavigation()
    {
        // Arrange
        var folderName = $"E2E Appearing %41 Page {Guid.NewGuid():N}";
        var motors = new List<Motor>();
        var page = await _fixture.CreatePageAsync();
        await page.GotoAsync($"{_fixture.ServerAddress}pages/{Uri.EscapeDataString(folderName)}/Motor");
        await Assertions.Expect(page.GetByText("Subject not found at path"))
            .ToBeVisibleAsync(new() { Timeout = PageLoadTimeout });

        try
        {
            // Act - the folder appears before the subject in it
            motors.Add(await AddMotorAsync(Root, $"{folderName}/Other.json", "E2E Other Motor"));
            motors.Add(await AddMotorAsync(Root, $"{folderName}/Motor.json", "E2E Appearing Motor"));

            // Assert
            await Assertions.Expect(page).ToHaveTitleAsync("E2E Appearing Motor - HomeBlaze", new() { Timeout = PageLoadTimeout });
            await Assertions.Expect(page.GetByText("Subject not found at path")).Not.ToBeVisibleAsync();
            Assert.EndsWith($"/pages/{Uri.EscapeDataString(folderName)}/Motor", page.Url);
        }
        finally
        {
            await RemoveAsync(Root, folderName, motors);
        }
    }

    [Fact]
    public async Task WhenSubjectsOnBrowserDeepLinkAreAdded_ThenPanesExtendToTheRequestedSubject()
    {
        // Arrange
        var folderName = $"E2E Appearing %41 Browser {Guid.NewGuid():N}";
        var motors = new List<Motor>();
        var page = await _fixture.CreatePageAsync();
        await page.GotoAsync($"{_fixture.ServerAddress}browser/{Uri.EscapeDataString(folderName)}/Motor");

        var paneTitles = page.Locator("#scrollContainer h1");
        await Assertions.Expect(paneTitles).ToHaveCountAsync(1, new() { Timeout = PageLoadTimeout });

        try
        {
            // Act
            motors.Add(await AddMotorAsync(Root, $"{folderName}/Other.json", "E2E Other Motor"));
            await Assertions.Expect(paneTitles).ToHaveCountAsync(2, new() { Timeout = PageLoadTimeout });
            await Assertions.Expect(paneTitles.Last).ToHaveTextAsync(folderName);

            motors.Add(await AddMotorAsync(Root, $"{folderName}/Motor.json", "E2E Appearing Motor"));

            // Assert
            await Assertions.Expect(paneTitles).ToHaveCountAsync(3, new() { Timeout = PageLoadTimeout });
            await Assertions.Expect(paneTitles.Last).ToHaveTextAsync("E2E Appearing Motor");
            Assert.EndsWith($"/browser/{Uri.EscapeDataString(folderName)}/Motor", page.Url);
        }
        finally
        {
            await RemoveAsync(Root, folderName, motors);
        }
    }

    [Fact]
    public async Task WhenBrowserNavigatesInAppToAKeyWithAnEscapeSequence_ThenPanesShowTheRequestedSubject()
    {
        // Arrange
        var folderName = $"E2E Navigated %41 Browser {Guid.NewGuid():N}";
        var motors = new List<Motor>();
        try
        {
            motors.Add(await AddMotorAsync(Root, $"{folderName}/Motor.json", "E2E Navigated Motor"));
            var page = await SubjectBrowserPage.OpenAsync(_fixture, "");
            var paneTitles = page.Locator("#scrollContainer h1");
            await Assertions.Expect(paneTitles).ToHaveCountAsync(1, new() { Timeout = PageLoadTimeout });

            // Act - the browser stays open, so it reads the path of the new location itself
            await page.EvaluateAsync("url => Blazor.navigateTo(url)", $"/browser/{Uri.EscapeDataString(folderName)}/Motor");

            // Assert
            await Assertions.Expect(paneTitles).ToHaveCountAsync(3, new() { Timeout = PageLoadTimeout });
            await Assertions.Expect(paneTitles.Last).ToHaveTextAsync("E2E Navigated Motor");
        }
        finally
        {
            await RemoveAsync(Root, folderName, motors);
        }
    }

    [Fact]
    public async Task WhenTypeOfFileAtPagePathChanges_ThenPageShowsTheNewSubject()
    {
        // Arrange
        var name = $"E2EReplaced{Guid.NewGuid():N}";
        var filePath = _fixture.GetPagePath($"{name}.json");
        await File.WriteAllTextAsync(filePath, """{ "$type": "HomeBlaze.Samples.Motor", "name": "E2E Replaced Motor" }""");
        try
        {
            await _fixture.ReconcileStorageAsync();
            var page = await _fixture.OpenSubjectPageAsync(name);
            await Assertions.Expect(page).ToHaveTitleAsync("E2E Replaced Motor - HomeBlaze", new() { Timeout = PageLoadTimeout });

            // Act - a subject of another type replaces the subject of the file
            await File.WriteAllTextAsync(filePath, """{ "$type": "HomeBlaze.Samples.SimulatedDoorLock", "name": "E2E Replacing Door Lock" }""");
            await _fixture.ReconcileStorageAsync();

            // Assert
            await Assertions.Expect(page).ToHaveTitleAsync("E2E Replacing Door Lock - HomeBlaze", new() { Timeout = PageLoadTimeout });
            Assert.EndsWith($"/pages/{name}", page.Url);
        }
        finally
        {
            await _fixture.DeleteStoredSubjectByNameAsync(name);
            File.Delete(filePath);
        }
    }

    [Fact]
    public async Task WhenAPlaceholderWithALongTypeNameIsShownOnAPhone_ThenItsTextWraps()
    {
        // Arrange
        var name = $"Placeholder{Guid.NewGuid():N}";
        var typeName = $"MyCompany.{new string('X', 90)}";
        var filePath = _fixture.GetPagePath($"{name}.json");
        await File.WriteAllTextAsync(filePath, $$"""{ "$type": "{{typeName}}" }""");
        try
        {
            await _fixture.ReconcileStorageAsync();
            var page = await _fixture.CreatePageAsync();
            await page.SetViewportSizeAsync(390, 844);

            // Act
            await page.GotoAsync($"{_fixture.ServerAddress}pages/{name}");

            // Assert
            var placeholder = page.Locator("[data-testid='unknown-subject']");
            await Assertions.Expect(placeholder).ToContainTextAsync(typeName, new() { Timeout = PageLoadTimeout });
            var right = await placeholder.GetByText(typeName).EvaluateAsync<double>(
                "element => { const range = document.createRange(); range.selectNodeContents(element); return range.getBoundingClientRect().right; }");
            Assert.InRange(right, 0, 390);
        }
        finally
        {
            File.Delete(filePath);
            await _fixture.ReconcileStorageAsync();
        }
    }

    [Fact]
    public async Task WhenTypeOfOpenPlaceholderIsLoaded_ThenBrowserPaneShowsRealSubject()
    {
        // Arrange
        var page = await _fixture.CreatePageAsync();
        await page.GotoAsync($"{_fixture.ServerAddress}browser/LateLoadedDevice");

        // The last pane is the selected subject; the root pane before it lists the real subject on its own.
        var selectedPaneTitle = page.Locator("#scrollContainer h1").Last;
        await Assertions.Expect(selectedPaneTitle).ToHaveTextAsync("LateLoadedDevice", new() { Timeout = PageLoadTimeout });
        await Assertions.Expect(page.GetByText("Type is not loaded.")).ToBeVisibleAsync();

        // Act
        _fixture.ServerServices.GetRequiredService<TypeProvider>().AddTypes([typeof(LateLoadedDevice)]);

        // Assert
        await Assertions.Expect(selectedPaneTitle).ToHaveTextAsync("E2E Late Loaded Device", new() { Timeout = PageLoadTimeout });
        await Assertions.Expect(page.GetByText("Type is not loaded.")).Not.ToBeVisibleAsync();
        Assert.EndsWith("/browser/LateLoadedDevice", page.Url);
    }

    [Fact]
    public async Task WhenPlaceholderTypeIsFixedAndSaved_ThenPageShowsRealSubjectAndFileKeepsTheText()
    {
        // Arrange - the test data is reset from the source before the server starts. The serializer would write neither the
        // formatting nor the unknown property of the text.
        const string savedText = """
            {
                "$type":   "HomeBlaze.Samples.Motor",
              "name": "E2E Saved Motor", "unknownProperty": [ 1,2 ]
            }
            """;
        var page = await _fixture.CreatePageAsync();
        await page.GotoAsync($"{_fixture.ServerAddress}pages/MistypedMotor");
        await Assertions.Expect(page).ToHaveTitleAsync("MistypedMotor - HomeBlaze", new() { Timeout = PageLoadTimeout });
        var placeholder = page.Locator("[data-testid='unknown-subject']");
        await Assertions.Expect(placeholder).ToContainTextAsync("HomeBlaze.Samples.MistypedMotor", new() { Timeout = PageLoadTimeout });
        await Assertions.Expect(placeholder).ToContainTextAsync("Check the type name, or that its plugin has loaded.");

        var editMenu = page.Locator("[data-testid='edit-mode-menu']");
        await Assertions.Expect(editMenu).ToBeVisibleAsync(new() { Timeout = PageLoadTimeout });
        await editMenu.ClickAsync();
        await page.GetByText("Source").ClickAsync();

        // The JSON editor appears once the file was read, so the content is set after that.
        await page.WaitForFunctionAsync(
            "() => window.monaco?.editor?.getEditors().length > 0",
            null,
            new() { Timeout = PageLoadTimeout });
        await page.EvaluateAsync(
            "content => monaco.editor.getEditors()[0].setValue(content)",
            savedText);
        await Assertions.Expect(page.Locator(".monaco-editor .view-lines")).ToContainTextAsync("HomeBlaze.Samples.Motor\"");

        // Act
        await page.Locator("[data-testid='save-button'] button").ClickAsync();

        // Assert
        await Assertions.Expect(page).ToHaveTitleAsync("E2E Saved Motor - HomeBlaze", new() { Timeout = PageLoadTimeout });
        await Assertions.Expect(page.GetByText("Configuration saved.")).ToBeVisibleAsync(new() { Timeout = PageLoadTimeout });
        Assert.Equal(savedText, await _fixture.ReadFileAsync(_fixture.GetPagePath("MistypedMotor.json")));
    }

    private IInterceptorSubject Root => _fixture.ServerServices.GetRequiredService<RootManager>().Root!;

    private static async Task<Motor> AddMotorAsync(IInterceptorSubject root, string path, string name)
    {
        var motor = new Motor(root.Context) { Name = name };
        await ((IStorageContainer)root).AddSubjectAsync(path, motor, CancellationToken.None);
        return motor;
    }

    private static async Task RemoveAsync(IInterceptorSubject root, string folderName, List<Motor> motors)
    {
        try
        {
            foreach (var motor in motors)
            {
                await ((IStorageContainer)root).DeleteSubjectAsync(motor, CancellationToken.None);
            }
        }
        finally
        {
            // The test data is reset by copying the source files over, so a folder a test adds stays on disk.
            var directory = Path.Combine(AppContext.BaseDirectory, "TestData", folderName);
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }
}
