using System.Text.Json;
using Bunit;
using HomeBlaze.Authorization;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components.Abstractions.Access;
using HomeBlaze.Components.Abstractions.TimeZones;
using HomeBlaze.Components.Tests.Access;
using HomeBlaze.Host.Components.Diagnostics;
using HomeBlaze.Services.Diagnostics;
using HomeBlaze.Services.Lifecycle;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.Host.Tests.Access;

/// <summary>
/// The logs and events tabs of the Host system page show entries only when the viewer may read the logs or events and run
/// their query, which returns the entries of every subject unfiltered.
/// </summary>
public sealed class HostSystemTabsAccessTests : WidgetAccessTestBase
{
    private readonly HostSystem _hostSystem;
    private readonly RecentLogStore _logStore = new();
    private readonly RecentEventStore _eventStore = new();

    public HostSystemTabsAccessTests()
    {
        Services.AddSingleton<ITimeZoneDisplay, TimeZoneDisplayService>();

        AddLogAndEvent();

        _hostSystem = new HostSystem(null, () => { }, NullLogger.Instance, _logStore, _eventStore);
        ((IInterceptorSubject)_hostSystem).Context.AddFallbackContext(InterceptorSubjectContext
            .Create()
            .WithFullPropertyTracking()
            .WithRegistry()
            .WithService<ILifecycleHandler>(() => new MethodPropertyInitializer(), handler => handler is MethodPropertyInitializer));
    }

    [Theory]
    [InlineData("log")]
    [InlineData("event")]
    public void WhenTheViewerMayRunTheQuery_ThenTheTabShowsTheEntries(string entryKind)
    {
        // Act
        var page = RenderPage();

        // Assert
        AssertShown(page, entryKind);
    }

    [Theory]
    [InlineData("log", false)]
    [InlineData("log", true)]
    [InlineData("event", false)]
    [InlineData("event", true)]
    public void WhenTheViewerMayNotRunTheQuery_ThenTheTabShowsNoEntry(string entryKind, bool mayNotReadTheStore)
    {
        // Arrange
        if (mayNotReadTheStore)
        {
            Permissions.CannotRead.Add(Member(_hostSystem, entryKind == "log" ? nameof(HostSystem.Logs) : nameof(HostSystem.Events)));
        }
        else
        {
            Permissions.CannotInvoke.Add(QueryMember(entryKind));
        }

        // Act
        var page = RenderPage();

        // Assert
        AssertDenied(page, entryKind);
        Assert.Empty(page.FindAll($"[data-testid='recent-{entryKind}s-counts']"));
        Assert.DoesNotContain(entryKind == "log" ? "Hall light unreachable" : "/Hall/Button", page.Markup, StringComparison.Ordinal);
        AssertShown(page, OtherKind(entryKind));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void WhenALogReaderRunsGetRecentLogs_ThenItRunsOnlyWhenTheRoleNamesTheUnfilteredTag(bool namesTheTag, bool expected)
    {
        // Arrange
        var logReader = new AuthorizationRole
        {
            Name = "log-reader",
            Includes = [BuiltInRoles.ReaderName],
            Allow = [new PermissionRule { Tags = namesTheTag ? [MemberTags.Unfiltered] : [], Actions = [PermissionAction.Read, AuthorizationActions.Execute] }]
        };
        new Authorization.Authorization(((IInterceptorSubject)_hostSystem).Context).ReplaceRoles([logReader]);
        using var service = new AuthorizationService(((IInterceptorSubject)_hostSystem).Context, () => _hostSystem);
        var permissions = PrincipalPermissions.Create(service, ["log-reader"], PrincipalKind.NonHuman, isAdministrator: false);
        Services.AddSingleton<IUserPermissions>(permissions);

        // Act
        var page = RenderPage();

        // Assert
        Assert.Equal(expected, page.FindAll("[data-testid='recent-log-row']").Count == 1);
    }

    [Theory]
    [InlineData("log")]
    [InlineData("event")]
    public async Task WhenTheViewerLosesAndRegainsTheRightToRunTheQuery_ThenTheTabHidesAndShowsTheEntries(string entryKind)
    {
        // Arrange
        // The other tab is open, so that only the change of the permissions hides the entries, not the refresh of the open tab.
        var page = RenderPage();
        await ClickAsync(page, $"[data-testid='host-system-tab-{OtherKind(entryKind)}s']");
        AssertShown(page, entryKind);

        // Act & Assert
        Permissions.CannotInvoke.Add(QueryMember(entryKind));
        Permissions.RaiseChanged();
        await page.WaitForAssertionAsync(() => AssertDenied(page, entryKind), TestTimeouts.Default);

        Permissions.CannotInvoke.Remove(QueryMember(entryKind));
        Permissions.RaiseChanged();
        await page.WaitForAssertionAsync(() => AssertShown(page, entryKind), TestTimeouts.Default);
    }

    [Theory]
    [InlineData("log")]
    [InlineData("event")]
    public async Task WhenTheRightIsLostWithoutAChangeOfThePermissions_ThenTheRefreshShowsNoNewEntryAndHidesTheOthers(string entryKind)
    {
        // Arrange
        var page = RenderPage();
        await ClickAsync(page, $"[data-testid='host-system-tab-{entryKind}s']");
        var maximumShownRows = 0;
        page.OnMarkupUpdated += (_, _) =>
            maximumShownRows = Math.Max(maximumShownRows, page.FindAll($"[data-testid='recent-{entryKind}-row']").Count);

        // Act
        Permissions.CannotInvoke.Add(QueryMember(entryKind));
        AddLogAndEvent();

        // Assert
        await page.WaitForAssertionAsync(() => AssertDenied(page, entryKind), TestTimeouts.Default);
        Assert.InRange(maximumShownRows, 0, 1);
    }

    [Fact]
    public async Task WhenThePermissionsChangeWhileTheEventsArePaused_ThenThePausedListStaysUntilTheViewerMayNoLongerRunTheQuery()
    {
        // Arrange
        // The Events tab is open, so that without the pause its refresh would show the new event.
        var page = RenderPage();
        await ClickAsync(page, "[data-testid='host-system-tab-events']");
        await ClickAsync(page, "[data-testid='recent-events-pause']");
        AddLogAndEvent();

        // Act & Assert
        Permissions.RaiseChanged();
        await page.WaitForAssertionAsync(() => page.Find(".recent-events-new"), TestTimeouts.Default);
        AssertShown(page, "event");

        Permissions.CannotInvoke.Add(QueryMember("event"));
        Permissions.RaiseChanged();
        await page.WaitForAssertionAsync(() => AssertDenied(page, "event"), TestTimeouts.Default);
    }

    private IRenderedComponent<HostSystemPage> RenderPage() =>
        Render<HostSystemPage>(parameters => parameters.Add(page => page.Subject, _hostSystem));

    // Waits for the click: Click alone returns before it is handled when the page is busy refreshing itself, and a new entry
    // could then show before the pause.
    private static Task ClickAsync(IRenderedComponent<HostSystemPage> page, string selector) =>
        page.InvokeAsync(() => page.Find(selector).Click());

    private RegisteredSubjectProperty QueryMember(string entryKind) => entryKind == "log"
        ? Member(_hostSystem.Logs, nameof(HostLogs.GetRecentLogs))
        : Member(_hostSystem.Events, nameof(HostEvents.GetRecentEvents));

    private static string OtherKind(string entryKind) => entryKind == "log" ? "event" : "log";

    private static void AssertShown(IRenderedComponent<HostSystemPage> page, string entryKind)
    {
        Assert.Single(page.FindAll($"[data-testid='recent-{entryKind}-row']"));
        Assert.Empty(page.FindAll($"[data-testid='recent-{entryKind}s-denied']"));
    }

    private static void AssertDenied(IRenderedComponent<HostSystemPage> page, string entryKind)
    {
        Assert.Empty(page.FindAll($"[data-testid='recent-{entryKind}-row']"));
        Assert.Equal(AccessDeniedTexts.Invoke, page.Find($"[data-testid='recent-{entryKind}s-denied']").TextContent.Trim());
    }

    private void AddLogAndEvent()
    {
        _logStore.Add("Devices.Hall", LogLevel.Warning, default, "Hall light unreachable", null);
        _eventStore.Add(new RecentEventEntry(DateTimeOffset.UtcNow, "/Hall/Button", "Button", "ButtonEvent", JsonDocument.Parse("{}").RootElement));
    }
}
