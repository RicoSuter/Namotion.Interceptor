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
    private readonly RecentEventStore _eventStore;

    public HostSystemTabsAccessTests()
    {
        Services.AddSingleton<ITimeZoneDisplay, TimeZoneDisplayService>();

        var logStore = new RecentLogStore();
        logStore.Add("Devices.Hall", LogLevel.Warning, default, "Hall light unreachable", null);
        _eventStore = new RecentEventStore();
        _eventStore.Add(CreateEvent("/Hall/Button"));

        _hostSystem = new HostSystem(null, () => { }, NullLogger.Instance, logStore, _eventStore);
        ((IInterceptorSubject)_hostSystem).Context.AddFallbackContext(InterceptorSubjectContext
            .Create()
            .WithFullPropertyTracking()
            .WithRegistry()
            .WithService<ILifecycleHandler>(() => new MethodPropertyInitializer(), handler => handler is MethodPropertyInitializer));
    }

    [Fact]
    public void WhenTheViewerMayRunGetRecentLogs_ThenTheLogsTabShowsTheEntries()
    {
        // Act
        var rendered = Render<RecentLogsTab>(parameters => parameters.Add(tab => tab.HostSystem, _hostSystem));

        // Assert
        Assert.Single(rendered.FindAll("[data-testid='recent-log-row']"));
        Assert.Empty(rendered.FindAll("[data-testid='recent-logs-denied']"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhenTheViewerMayNotRunGetRecentLogs_ThenTheLogsTabShowsNoEntry(bool mayNotReadTheLogs)
    {
        // Arrange
        if (mayNotReadTheLogs)
        {
            Permissions.CannotRead.Add(Member(_hostSystem, nameof(HostSystem.Logs)));
        }
        else
        {
            Permissions.CannotInvoke.Add(Member(_hostSystem.Logs, nameof(HostLogs.GetRecentLogs)));
        }

        // Act
        var rendered = Render<RecentLogsTab>(parameters => parameters.Add(tab => tab.HostSystem, _hostSystem));

        // Assert
        Assert.Empty(rendered.FindAll("[data-testid='recent-log-row']"));
        Assert.Empty(rendered.FindAll("[data-testid='recent-logs-counts']"));
        Assert.DoesNotContain("Hall light unreachable", rendered.Markup, StringComparison.Ordinal);
        Assert.Equal(AccessDeniedTexts.Invoke, rendered.Find("[data-testid='recent-logs-denied']").TextContent.Trim());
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
        var rendered = Render<RecentLogsTab>(parameters => parameters.Add(tab => tab.HostSystem, _hostSystem));

        // Assert
        Assert.Equal(expected, rendered.FindAll("[data-testid='recent-log-row']").Count == 1);
    }

    [Fact]
    public void WhenTheViewerMayRunGetRecentEvents_ThenTheEventsTabShowsTheEntries()
    {
        // Act
        var rendered = Render<RecentEventsTab>(parameters => parameters.Add(tab => tab.HostSystem, _hostSystem));

        // Assert
        Assert.Single(rendered.FindAll("[data-testid='recent-event-row']"));
        Assert.Empty(rendered.FindAll("[data-testid='recent-events-denied']"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhenTheViewerMayNotRunGetRecentEvents_ThenTheEventsTabShowsNoEntry(bool mayNotReadTheEvents)
    {
        // Arrange
        if (mayNotReadTheEvents)
        {
            Permissions.CannotRead.Add(Member(_hostSystem, nameof(HostSystem.Events)));
        }
        else
        {
            Permissions.CannotInvoke.Add(Member(_hostSystem.Events, nameof(HostEvents.GetRecentEvents)));
        }

        // Act
        var rendered = Render<RecentEventsTab>(parameters => parameters.Add(tab => tab.HostSystem, _hostSystem));

        // Assert
        Assert.Empty(rendered.FindAll("[data-testid='recent-event-row']"));
        Assert.Empty(rendered.FindAll("[data-testid='recent-events-counts']"));
        Assert.DoesNotContain("/Hall/Button", rendered.Markup, StringComparison.Ordinal);
        Assert.Equal(AccessDeniedTexts.Invoke, rendered.Find("[data-testid='recent-events-denied']").TextContent.Trim());
    }

    [Fact]
    public void WhenTheViewerLosesAndRegainsTheRightToRunGetRecentLogs_ThenTheLogsTabHidesAndShowsTheEntries()
    {
        // Arrange
        var member = Member(_hostSystem.Logs, nameof(HostLogs.GetRecentLogs));
        var rendered = Render<RecentLogsTab>(parameters => parameters.Add(tab => tab.HostSystem, _hostSystem));
        Assert.Single(rendered.FindAll("[data-testid='recent-log-row']"));

        // Act
        Permissions.CannotInvoke.Add(member);
        Permissions.RaiseChanged();
        rendered.WaitForAssertion(() => Assert.Empty(rendered.FindAll("[data-testid='recent-log-row']")), TestTimeouts.Default);
        Permissions.CannotInvoke.Remove(member);
        Permissions.RaiseChanged();

        // Assert
        rendered.WaitForAssertion(() => Assert.Single(rendered.FindAll("[data-testid='recent-log-row']")), TestTimeouts.Default);
    }

    [Fact]
    public void WhenTheViewerLosesTheRightToRunGetRecentEvents_ThenTheEventsTabNoLongerShowsTheEntries()
    {
        // Arrange
        var rendered = Render<RecentEventsTab>(parameters => parameters.Add(tab => tab.HostSystem, _hostSystem));
        Assert.Single(rendered.FindAll("[data-testid='recent-event-row']"));

        // Act
        Permissions.CannotInvoke.Add(Member(_hostSystem.Events, nameof(HostEvents.GetRecentEvents)));
        Permissions.RaiseChanged();

        // Assert
        rendered.WaitForAssertion(() =>
        {
            Assert.Empty(rendered.FindAll("[data-testid='recent-event-row']"));
            Assert.Single(rendered.FindAll("[data-testid='recent-events-denied']"));
        }, TestTimeouts.Default);
    }

    [Fact]
    public void WhenThePermissionsChangeWhileTheEventsArePaused_ThenThePausedListStaysUntilTheViewerMayNoLongerRunTheQuery()
    {
        // Arrange
        var rendered = Render<RecentEventsTab>(parameters => parameters.Add(tab => tab.HostSystem, _hostSystem));
        rendered.Find("[data-testid='recent-events-pause']").Click();
        _eventStore.Add(CreateEvent("/Hall/Door"));

        // Act
        Permissions.RaiseChanged();
        var keptRows = rendered.FindAll("[data-testid='recent-event-row']").Count;
        Permissions.CannotInvoke.Add(Member(_hostSystem.Events, nameof(HostEvents.GetRecentEvents)));
        Permissions.RaiseChanged();

        // Assert
        Assert.Equal(1, keptRows);
        rendered.WaitForAssertion(() =>
        {
            Assert.Empty(rendered.FindAll("[data-testid='recent-event-row']"));
            Assert.Single(rendered.FindAll("[data-testid='recent-events-denied']"));
        }, TestTimeouts.Default);
    }

    private static RecentEventEntry CreateEvent(string subjectPath) =>
        new(DateTimeOffset.UtcNow, subjectPath, "Button", "ButtonEvent", JsonDocument.Parse("{}").RootElement);
}
