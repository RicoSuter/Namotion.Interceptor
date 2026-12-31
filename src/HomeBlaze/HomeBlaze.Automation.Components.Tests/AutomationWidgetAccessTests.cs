using Bunit;
using HomeBlaze.Automation.Components.Tests.Testing;
using HomeBlaze.Components.Abstractions.TimeZones;
using HomeBlaze.Components.Tests.Access;
using HomeBlaze.Services;
using Microsoft.Extensions.DependencyInjection;
using Namotion.Interceptor;

namespace HomeBlaze.Automation.Components.Tests;

/// <summary>
/// The widget shows only the values the viewer may read.
/// </summary>
public sealed class AutomationWidgetAccessTests : WidgetAccessTestBase
{
    private readonly Automation _automation;
    private readonly AutomationRule _rule = new() { Name = "Retract blinds" };

    public AutomationWidgetAccessTests()
    {
        Services.AddSingleton<ITimeZoneDisplay, TimeZoneDisplayService>();
        Services.AddSingleton(TimeProvider.System);
        Services.AddSingleton(new SubjectPathResolver(InterceptorSubjectContext.Create(), () => null));
        _automation = Attach(TestAutomations.Create(created =>
        {
            created.Name = "Blinds";
            created.Rules = new Dictionary<string, AutomationRule> { ["retract"] = _rule };
        }));

        // The runtime sets the status, so the test sets it through the registered member.
        Member(_rule, nameof(AutomationRule.Status)).SetValue("On: Waiting since 12:01");
    }

    [Fact]
    public void WhenMembersAreNotReadable_ThenTheWidgetLeavesThemOut()
    {
        // Arrange
        var shown = RenderWidget();
        Permissions.CannotRead.Add(Member(_automation, nameof(Automation.Title)));
        Permissions.CannotRead.Add(Member(_automation, nameof(Automation.Status)));
        Permissions.CannotRead.Add(Member(_rule, nameof(AutomationRule.Status)));

        // Act
        var hidden = RenderWidget();

        // Assert
        Assert.All(
            ["Blinds", "Retract blinds: Waiting since 12:01", "automation-widget-status", "No states, 1 rule"],
            text => Assert.Contains(text, shown, StringComparison.Ordinal));
        Assert.All(
            ["Blinds", "Waiting", "automation-widget-status"],
            text => Assert.DoesNotContain(text, hidden, StringComparison.Ordinal));
        Assert.Contains("No states, 1 rule", hidden, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenTheRulesAreNotReadable_ThenTheWidgetNeitherCountsNorNamesThem()
    {
        // Arrange
        Permissions.CannotRead.Add(Member(_automation, nameof(Automation.Rules)));

        // Act
        var hidden = RenderWidget();

        // Assert
        Assert.Contains("No states", hidden, StringComparison.Ordinal);
        Assert.DoesNotContain("rule", hidden, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Retract", hidden, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenTheStatesAreNotReadable_ThenTheWidgetDoesNotSayThatThereAreNone()
    {
        // Arrange
        Permissions.CannotRead.Add(Member(_automation, nameof(Automation.States)));
        Permissions.CannotRead.Add(Member(_automation, nameof(Automation.CurrentState)));

        // Act
        var hidden = RenderWidget();

        // Assert
        Assert.DoesNotContain("No states", hidden, StringComparison.Ordinal);
        Assert.DoesNotContain("No current state", hidden, StringComparison.Ordinal);
    }

    private string RenderWidget() =>
        Render<AutomationWidget>(parameters => parameters.Add(widget => widget.Subject, _automation)).Markup;
}
