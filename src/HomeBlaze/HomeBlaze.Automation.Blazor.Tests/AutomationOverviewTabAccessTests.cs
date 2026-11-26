using Bunit;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Automation.Blazor.Diagram;
using HomeBlaze.Automation.Blazor.Tests.Testing;
using HomeBlaze.Components.Abstractions.TimeZones;
using HomeBlaze.Components.Tests.Access;
using HomeBlaze.Services;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking;

namespace HomeBlaze.Automation.Blazor.Tests;

/// <summary>
/// The overview of an automation shows the status, last trigger and run count of a rule only when the viewer may read them,
/// as the Runs tab lists the runs of a rule only then.
/// </summary>
public sealed class AutomationOverviewTabAccessTests : BunitContext, IAsyncLifetime
{
    private readonly TestUserPermissions _permissions = new();
    private readonly Automation _automation;
    private readonly AutomationRule _rule;

    public AutomationOverviewTabAccessTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddMudServices(options => options.PopoverOptions.CheckForPopoverProvider = false);
        Services.AddSingleton<ITimeZoneDisplay, TimeZoneDisplayService>();
        Services.AddSingleton(TimeProvider.System);
        Services.AddSingleton(new SubjectPathResolver(InterceptorSubjectContext.Create(), () => null));
        Services.AddSingleton<IUserPermissions>(_permissions);

        _rule = new AutomationRule { Name = "Retract blinds" };
        SetRunProperty(_rule, nameof(AutomationRule.RunCount), 42L);
        SetRunProperty(_rule, nameof(AutomationRule.Status), "Armed");
        SetRunProperty(_rule, nameof(AutomationRule.LastTriggeredAt), new DateTimeOffset(2026, 11, 6, 12, 0, 0, TimeSpan.Zero));
        _automation = TestAutomations.Create(created => created.Rules = new Dictionary<string, AutomationRule> { ["retract"] = _rule });
        ((IInterceptorSubject)_automation).Context.AddFallbackContext(InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry());
    }

    public Task InitializeAsync() => Task.CompletedTask;

    // MudBlazor's services only dispose asynchronously, which xUnit 2 calls through IAsyncLifetime alone.
    async Task IAsyncLifetime.DisposeAsync() => await DisposeAsync();

    // The run properties are set by the runtime only, so a test sets them through the property metadata of the subject.
    private static void SetRunProperty(AutomationRule rule, string propertyName, object? value) =>
        ((IInterceptorSubject)rule).Properties[propertyName].SetValue!(rule, value);

    private IRenderedComponent<AutomationOverviewTab> RenderTab() =>
        Render<AutomationOverviewTab>(parameters => parameters
            .Add(tab => tab.Automation, _automation)
            .Add(tab => tab.Layout, StateDiagramLayout.Create([], null, [])));

    [Fact]
    public void WhenTheViewerMayReadTheRunValuesOfARule_ThenTheOverviewShowsThem()
    {
        // Act
        var rendered = RenderTab();

        // Assert
        var row = rendered.Find("[data-testid='automation-rule-row']");
        Assert.Contains("42", row.TextContent, StringComparison.Ordinal);
        Assert.Contains("Armed", row.TextContent, StringComparison.Ordinal);
        Assert.DoesNotContain("Never", row.TextContent, StringComparison.Ordinal);
        Assert.Contains("42 runs", rendered.Find("[data-testid='automation-rule-card']").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenTheViewerMayNotReadTheRunValuesOfARule_ThenTheOverviewShowsThemAsMissing()
    {
        // Arrange
        var rule = _rule.TryGetRegisteredSubject()!;
        _permissions.CannotRead.Add(rule.TryGetProperty(nameof(AutomationRule.RunCount))!);
        _permissions.CannotRead.Add(rule.TryGetProperty(nameof(AutomationRule.Status))!);
        _permissions.CannotRead.Add(rule.TryGetProperty(nameof(AutomationRule.LastTriggeredAt))!);

        // Act
        var rendered = RenderTab();

        // Assert
        var row = rendered.Find("[data-testid='automation-rule-row']");
        var card = rendered.Find("[data-testid='automation-rule-card']");
        Assert.DoesNotContain("42", row.TextContent, StringComparison.Ordinal);
        Assert.DoesNotContain("Armed", row.TextContent, StringComparison.Ordinal);
        Assert.DoesNotContain("Never", row.TextContent, StringComparison.Ordinal);
        Assert.Empty(rendered.FindAll(".automation-rule-status"));
        Assert.Contains("Last – · – runs", card.TextContent, StringComparison.Ordinal);
    }
}
