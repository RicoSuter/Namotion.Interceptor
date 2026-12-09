using HomeBlaze.Abstractions;
using HomeBlaze.Automation;
using HomeBlaze.E2E.Tests.Infrastructure;
using HomeBlaze.Services;
using HomeBlaze.Services.Diagnostics;
using HomeBlaze.Services.Navigation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Namotion.Interceptor.Testing;

namespace HomeBlaze.E2E.Tests;

/// <summary>
/// E2E tests for the page of the Host system: its overview and its live tabs of recent logs and recent events.
/// </summary>
[Collection(nameof(PlaywrightCollection))]
[Trait("Category", "Integration")]
public class HostSystemPageTests
{
    private const int Timeout = 30000;

    private readonly PlaywrightFixture _fixture;

    public HostSystemPageTests(PlaywrightFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task WhenHostSystemPageIsOpened_ThenOverviewShowsTheProperties()
    {
        // Arrange
        await using var hostSystem = await AddHostSystemAsync();

        // Act
        var page = await _fixture.OpenSubjectPageAsync(hostSystem.Name);

        // Assert
        var hostSystemPage = page.GetByTestId("host-system-page");
        await Assertions.Expect(hostSystemPage.GetByTestId("host-system-tab-overview")).ToBeVisibleAsync(new() { Timeout = Timeout });
        await Assertions.Expect(page.GetByRole(AriaRole.Tab, new() { Name = "Overview" })).ToHaveAttributeAsync("aria-selected", "true");
        var machineName = hostSystemPage.GetByTestId("subject-pane-value")
            .Filter(new() { HasText = "Machine" })
            .Filter(new() { HasText = hostSystem.Subject.MachineName });
        await Assertions.Expect(machineName).ToBeVisibleAsync(new() { Timeout = Timeout });
    }

    [Fact]
    public async Task WhenAnEventIsPublished_ThenTheEventsTabShowsIt()
    {
        // Arrange
        await using var hostSystem = await AddHostSystemAsync();
        await using var automation = await AddStateChangingAutomationAsync();
        var page = await _fixture.OpenSubjectPageAsync(hostSystem.Name);
        await OpenEventsTabAsync(page);

        // Act
        automation.Subject.Name = "Go";

        // Assert
        var row = GetEventRows(page, automation.Name).First;
        await Assertions.Expect(row).ToContainTextAsync("AutomationStateChangedEvent", new() { Timeout = Timeout });
        await Assertions.Expect(row.GetByTestId("recent-event-payload")).ToContainTextAsync("Running", new() { Timeout = Timeout });
        await row.ClickAsync();
        await Assertions.Expect(row.GetByTestId("recent-event-payload")).ToContainTextAsync("\"newState\": \"Running\"");
    }

    [Fact]
    public async Task WhenPaused_ThenNewEventsDoNotAppearUntilResumed()
    {
        // Arrange
        await using var hostSystem = await AddHostSystemAsync();
        await using var automation = await AddStateChangingAutomationAsync();
        var page = await _fixture.OpenSubjectPageAsync(hostSystem.Name);
        await OpenEventsTabAsync(page);
        var pause = page.GetByTestId("recent-events-pause");
        await pause.ClickAsync();
        await Assertions.Expect(pause).ToHaveAttributeAsync("aria-pressed", "true");

        // Act
        automation.Subject.Name = "Go";
        await AsyncTestHelpers.WaitUntilAsync(
            () => hostSystem.Subject.Events.GetRecentEvents(eventType: nameof(AutomationStateChangedEvent), maxCount: 500)
                .Any(entry => entry.SubjectPath?.Contains(automation.Name, StringComparison.Ordinal) == true
                    && entry.Payload.GetRawText().Contains("Running", StringComparison.Ordinal)),
            message: "The Host system did not keep the state change of the automation");

        // Assert
        // The page has seen the new event once it says so, and still lists none of it while paused.
        await Assertions.Expect(page.GetByTestId("recent-events-new")).ToBeVisibleAsync(new() { Timeout = Timeout });
        await Assertions.Expect(GetEventRows(page, automation.Name).Filter(new() { HasText = "Running" })).ToHaveCountAsync(0);

        await pause.ClickAsync();
        await Assertions.Expect(GetEventRows(page, automation.Name).Filter(new() { HasText = "Running" })).ToHaveCountAsync(1, new() { Timeout = Timeout });
        await Assertions.Expect(page.GetByTestId("recent-events-new")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task WhenTheHostSystemPollsAfterTheLastEvent_ThenTheEventsTabShowsTheNewKeptCount()
    {
        // Arrange
        await using var hostSystem = await AddHostSystemAsync();
        await using var automation = await AddStateChangingAutomationAsync();
        var page = await _fixture.OpenSubjectPageAsync(hostSystem.Name);
        await OpenEventsTabAsync(page);
        automation.Subject.Name = "Go";
        await Assertions.Expect(GetEventRows(page, automation.Name).Filter(new() { HasText = "Running" })).ToHaveCountAsync(1, new() { Timeout = Timeout });

        // Act
        // Applying the configuration polls at once, which refreshes the counts without a new event.
        var lastUpdated = hostSystem.Subject.LastUpdated;
        await hostSystem.Subject.ApplyConfigurationAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(
            () => hostSystem.Subject.LastUpdated != lastUpdated,
            message: "The Host system did not poll");

        // Assert
        await Assertions.Expect(page.GetByTestId("recent-events-counts"))
            .ToContainTextAsync($"{hostSystem.Subject.Events.EntryCount:N0} kept", new() { Timeout = Timeout });
    }

    [Fact]
    public async Task WhenLogsChildIsClickedInOverview_ThenTheLogsTabIsShown()
    {
        // Arrange
        await using var hostSystem = await AddHostSystemAsync();
        var page = await _fixture.OpenSubjectPageAsync(hostSystem.Name);
        var overview = page.GetByTestId("host-system-page").GetByTestId("subject-pane-content");
        var logsChild = overview.GetByText("Logs", new() { Exact = true });
        await Assertions.Expect(logsChild).ToBeVisibleAsync(new() { Timeout = Timeout });

        // Act
        await logsChild.ClickAsync();

        // Assert
        await Assertions.Expect(page.GetByRole(AriaRole.Tab, new() { Name = "Logs" })).ToHaveAttributeAsync("aria-selected", "true", new() { Timeout = Timeout });
        await Assertions.Expect(page.GetByTestId("recent-logs-level")).ToBeVisibleAsync();
        Assert.Contains($"pages/{hostSystem.Name}", page.Url);
    }

    [Fact]
    public async Task WhenProcessChildIsClickedInOverview_ThenTheSubjectBrowserOpensAtTheChild()
    {
        // Arrange
        await using var hostSystem = await AddHostSystemAsync();
        var page = await _fixture.OpenSubjectPageAsync(hostSystem.Name);
        var overview = page.GetByTestId("host-system-page").GetByTestId("subject-pane-content");
        var processChild = overview.GetByText("Process", new() { Exact = true });
        await Assertions.Expect(processChild).ToBeVisibleAsync(new() { Timeout = Timeout });
        var routePath = _fixture.ServerServices.GetRequiredService<SubjectPathResolver>().GetPath(hostSystem.Subject.Process, PathStyle.Route);
        Assert.NotNull(routePath);
        var expectedUrl = $"{_fixture.ServerAddress.TrimEnd('/')}{BrowserUrls.FromRoutePath(routePath)}";

        // Act
        await processChild.ClickAsync();

        // Assert
        await _fixture.WaitForUrlAsync(page, url => url == expectedUrl);
        await Assertions.Expect(page.GetByTestId("subject-pane").Last.GetByRole(AriaRole.Heading, new() { Name = "Process" }))
            .ToBeVisibleAsync(new() { Timeout = Timeout });
    }

    /// <summary>
    /// Stores a Host system and waits until it runs, so that it keeps the events published from then on. Disposing it
    /// waits until it stopped, so that the Host system of the next test can keep the events.
    /// </summary>
    private async Task<RunningHostSystem> AddHostSystemAsync()
    {
        var stored = await _fixture.AddStoredSubjectAsync<HostSystem>(_ => { });
        await AsyncTestHelpers.WaitUntilAsync(
            () => stored.Subject.Status != ServiceStatus.Stopped,
            message: "The Host system did not start");
        return new RunningHostSystem(stored);
    }

    /// <summary>Adds an automation that changes its state from Idle to Running once it is named Go.</summary>
    private Task<StoredSubject<HomeBlaze.Automation.Automation>> AddStateChangingAutomationAsync() =>
        _fixture.AddStoredAutomationAsync(created =>
        {
            created.Name = "Starter";
            created.States = ["Idle", "Running"];
            created.InitialState = "Idle";
            created.Rules = new Dictionary<string, AutomationRule>
            {
                ["start"] = new()
                {
                    Name = "Start",
                    Mode = AutomationRuleMode.On,
                    InState = "Idle",
                    Triggers = [new PropertyTrigger { Expression = "../Name == Go" }],
                    Actions = [new ChangeStateAction { Id = "state-1", TargetState = "Running" }]
                }
            };
        });

    private static async Task OpenEventsTabAsync(IPage page)
    {
        await page.GetByRole(AriaRole.Tab, new() { Name = "Events" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("recent-events-pause")).ToBeVisibleAsync(new() { Timeout = Timeout });
    }

    private static ILocator GetEventRows(IPage page, string automationName) =>
        page.GetByTestId("recent-event-row").Filter(new() { HasText = automationName });

    private sealed class RunningHostSystem(StoredSubject<HostSystem> stored) : IAsyncDisposable
    {
        public string Name => stored.Name;

        public HostSystem Subject => stored.Subject;

        public async ValueTask DisposeAsync()
        {
            await stored.DisposeAsync();
            await AsyncTestHelpers.WaitUntilAsync(
                () => stored.Subject.Status == ServiceStatus.Stopped,
                message: "The Host system did not stop");
        }
    }
}
