using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Automation.Components.Editing;
using HomeBlaze.Automation.Components.Tests.Testing;
using HomeBlaze.Components.Abstractions.TimeZones;

namespace HomeBlaze.Automation.Components.Tests.Editing;

public class RuleExpressionsTests
{
    [Fact]
    public void WhenExpressionsAreChecked_ThenTheVariablesOfTheirPlaceApply()
    {
        // Arrange
        var expressions = TestAutomations.Expressions();

        // Act
        var eventInCondition = expressions.Validate("event/State == On");
        var eventInFilter = RuleExpressions.ValidateFilter("event/State == On");
        var template = expressions.ValidateTemplate("Value {{ /a/B }}");

        // Assert
        Assert.NotNull(eventInCondition);
        Assert.Null(eventInFilter);
        Assert.Null(template);
    }

    [Fact]
    public void WhenTheRuleHasAnEventTrigger_ThenItsActionsMayReadTheEventButItsConditionsMayNot()
    {
        // Arrange
        var expressions = TestAutomations.Expressions(allowsEvent: true);

        // Act
        var inAction = expressions.Validate("event/State == On");
        var inCondition = RuleExpressions.ValidateCondition("event/State == On");
        var conditionPreview = expressions.PrepareConditionPreview("event/State == On");

        // Assert
        Assert.Null(inAction);
        Assert.NotNull(inCondition);
        Assert.Null(conditionPreview);
    }

    [Fact]
    public void WhenAnExpressionIsPreviewed_ThenItHasItsResultOrNothingWhenInvalid()
    {
        // Arrange
        var expressions = TestAutomations.Expressions();

        // Act
        var valid = expressions.PrepareConditionPreview("2 > 1");
        var invalid = expressions.PrepareConditionPreview("2 >");

        // Assert
        Assert.NotNull(valid);
        Assert.True(valid().Result);
        Assert.Null(invalid);
    }

    [Fact]
    public void WhenATemplateIsPrepared_ThenItRendersItsTextOrIsNothingWhenInvalid()
    {
        // Arrange
        var expressions = TestAutomations.Expressions();

        // Act
        var valid = expressions.PrepareTemplatePreview("Sum {{ 1 + 2 | raw }}");
        var invalid = expressions.PrepareTemplatePreview("Sum {{ 1 +");

        // Assert
        Assert.NotNull(valid);
        Assert.Equal("Sum 3", valid());
        Assert.Null(invalid);
    }

    [Fact]
    public void WhenAnExpressionIsPreviewed_ThenItsRelativePathsStartAtTheSavedRuleAndItsInstantsUseTheViewerZone()
    {
        // Arrange
        var viewerZone = new TimeZoneDisplayService();
        viewerZone.SetResolved(TimeZonePreference.Automatic, TimeZoneInfo.CreateCustomTimeZone("plus5", TimeSpan.FromHours(5), "plus5", "plus5"));
        var automation = TestAutomations.Create();
        ((IInterceptorSubject)automation).Context.AddFallbackContext(InterceptorSubjectContext.Create().WithRegistry().WithParents());
        automation.Rules = new Dictionary<string, AutomationRule> { ["rule"] = new() { Name = "Rule" } };
        var withViewerZone = new RuleExpressions(automation, "rule", allowsEvent: false, FixedPermissions.Unrestricted, viewerZone);

        // Act
        var relative = withViewerZone.PrepareConditionPreview("./Name == Rule")?.Invoke();
        var viewer = withViewerZone.PrepareConditionPreview("now")?.Invoke();
        var server = new RuleExpressions(automation, "rule", allowsEvent: false, FixedPermissions.DenyAll).PrepareConditionPreview("now")?.Invoke();

        // Assert
        Assert.True(relative?.Result);
        Assert.Equal("Rule", withViewerZone.PrepareTemplatePreview("{{ ./Name }}")?.Invoke());
        Assert.NotNull(viewer);
        Assert.NotNull(server);
        Assert.Contains("+05:00", viewer.Text);
        Assert.NotEqual(viewer.Text, server.Text);
    }
}
