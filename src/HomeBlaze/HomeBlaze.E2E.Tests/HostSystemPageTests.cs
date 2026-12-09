using HomeBlaze.Abstractions;
using HomeBlaze.Automation;
using HomeBlaze.E2E.Tests.Infrastructure;
using HomeBlaze.Services;
using HomeBlaze.Services.Diagnostics;
using Microsoft.Playwright;
using Namotion.Interceptor.Testing;

namespace HomeBlaze.E2E.Tests;

/// <summary>
/// E2E tests for the page of the Host system: its live tabs of recent logs and recent events.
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
    public async Task WhenHostSystemPageIsOpened_ThenTheLogsTabIsSelected()
    {
        // Arrange
        await using var hostSystem = await AddHostSystemAsync();

        // Act
        var page = await _fixture.OpenSubjectPageAsync(hostSystem.Name);

        // Assert
        await Assertions.Expect(page.GetByRole(AriaRole.Tab, new() { Name = "Logs" })).ToHaveAttributeAsync("aria-selected", "true", new() { Timeout = Timeout });
        await Assertions.Expect(page.GetByRole(AriaRole.Tab, new() { Name = "Overview" })).ToHaveCountAsync(0);
        await Assertions.Expect(page.GetByTestId("recent-logs-level")).ToBeVisibleAsync(new() { Timeout = Timeout });
        await Assertions.Expect(page.GetByTestId("recent-logs-counts")).ToContainTextAsync($"of {hostSystem.Subject.Logs.Capacity:N0} entries");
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
        await Assertions.Expect(page.Locator(".recent-events-new")).ToBeVisibleAsync(new() { Timeout = Timeout });
        await Assertions.Expect(GetEventRows(page, automation.Name).Filter(new() { HasText = "Running" })).ToHaveCountAsync(0);

        await pause.ClickAsync();
        await Assertions.Expect(GetEventRows(page, automation.Name).Filter(new() { HasText = "Running" })).ToHaveCountAsync(1, new() { Timeout = Timeout });
        await Assertions.Expect(page.Locator(".recent-events-new")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task WhenAnEventIsKeptBetweenPolls_ThenTheEventsTabShowsTheNewKeptCount()
    {
        // Arrange
        // The Host system polls at start and once more when its first rate window passed, then not for an hour, so its
        // count properties stay as they were before the event.
        await using var hostSystem = await AddHostSystemAsync(created => created.PollingInterval = TimeSpan.FromHours(1));
        await AsyncTestHelpers.WaitUntilAsync(
            () => hostSystem.Subject.Process.CpuUsage is not null,
            message: "The Host system did not poll after its first rate window");
        await using var automation = await AddStateChangingAutomationAsync();
        var page = await _fixture.OpenSubjectPageAsync(hostSystem.Name);
        await OpenEventsTabAsync(page);
        var lastUpdated = hostSystem.Subject.LastUpdated;

        // Act
        automation.Subject.Name = "Go";
        await Assertions.Expect(GetEventRows(page, automation.Name).Filter(new() { HasText = "Running" })).ToHaveCountAsync(1, new() { Timeout = Timeout });

        // Assert
        await Assertions.Expect(page.GetByTestId("recent-events-counts"))
            .ToContainTextAsync($"{hostSystem.Subject.Events.CurrentEntryCount:N0} of {hostSystem.Subject.Events.Capacity:N0} events", new() { Timeout = Timeout });
        Assert.Equal(lastUpdated, hostSystem.Subject.LastUpdated);
        Assert.NotEqual(hostSystem.Subject.Events.EntryCount, hostSystem.Subject.Events.CurrentEntryCount);
    }

    /// <summary>
    /// Stores a Host system and waits until it runs, so that it keeps the events published from then on. Disposing it
    /// waits until it stopped, so that the Host system of the next test can keep the events.
    /// </summary>
    private async Task<RunningHostSystem> AddHostSystemAsync(Action<HostSystem>? configure = null)
    {
        var stored = await _fixture.AddStoredSubjectAsync<HostSystem>(configure ?? (_ => { }));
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
