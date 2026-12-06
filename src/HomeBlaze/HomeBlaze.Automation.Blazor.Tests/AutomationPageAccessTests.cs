using Bunit;
using HomeBlaze.Automation.Blazor.Tests.Testing;
using HomeBlaze.Components.Abstractions.TimeZones;
using HomeBlaze.Components.Tests.Access;
using HomeBlaze.Services;
using HomeBlaze.Services.Components;
using Microsoft.Extensions.DependencyInjection;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;

namespace HomeBlaze.Automation.Blazor.Tests;

public sealed class AutomationPageAccessTests : WidgetAccessTestBase
{
    private readonly Automation _automation;
    private readonly AutomationRule _rule;

    public AutomationPageAccessTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<ITimeZoneDisplay, TimeZoneDisplayService>();
        Services.AddSingleton(TimeProvider.System);
        Services.AddSingleton(new SubjectPathResolver(InterceptorSubjectContext.Create(), () => null));
        Services.AddSingleton(new SubjectComponentRegistry(new TypeProvider()));

        _rule = new AutomationRule { Name = "Retract blinds" };
        SetRunProperty(_rule, nameof(AutomationRule.RunCount), 1L);
        SetRunProperty(_rule, nameof(AutomationRule.LastRunOutcome), AutomationRunOutcome.Succeeded);
        SetRunProperty(_rule, nameof(AutomationRule.LastRunMessage), "Ran /Blinds/Close()");
        _automation = TestAutomations.Create(created => created.Rules = new Dictionary<string, AutomationRule> { ["retract"] = _rule });
        ((IInterceptorSubject)_automation).Context.AddFallbackContext(InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry());
    }

    // The run properties are set by the runtime only, so a test sets them through the property metadata of the subject.
    private static void SetRunProperty(AutomationRule rule, string propertyName, object? value) =>
        ((IInterceptorSubject)rule).Properties[propertyName].SetValue!(rule, value);

    [Fact]
    public void WhenTheViewerMayNotReadTheRoles_ThenThePageShowsNeitherTheRolesNorTheirError()
    {
        // Arrange
        _automation.Roles = ["ghost"];
        _automation.Rules = new Dictionary<string, AutomationRule>
        {
            ["retract"] = new() { Name = "Retract blinds", Actions = [new InvokeOperationAction { Id = "call-1", OperationPath = "/Blinds/Close" }] }
        };
        var rendered = Render<AutomationPage>(parameters => parameters.Add(page => page.Subject, _automation));
        rendered.WaitForAssertion(() =>
        {
            Assert.Single(rendered.FindAll("[data-testid='automation-roles']"));
            Assert.Single(rendered.FindAll("[data-testid='automation-roles-error']"));
        }, TestTimeouts.Default);

        // Act
        Permissions.CannotRead.Add(_automation.TryGetRegisteredSubject()!.TryGetProperty(nameof(Automation.Roles))!);
        Permissions.RaiseChanged();

        // Assert
        rendered.WaitForAssertion(() =>
        {
            Assert.Empty(rendered.FindAll("[data-testid='automation-roles']"));
            Assert.Empty(rendered.FindAll("[data-testid='automation-roles-error']"));
        }, TestTimeouts.Default);
    }

    [Fact]
    public void WhenTheViewerLosesTheRightToReadTheRunsAfterTheyLoaded_ThenThePageNoLongerListsThem()
    {
        // Arrange
        var rendered = Render<AutomationPage>(parameters => parameters.Add(page => page.Subject, _automation));
        rendered.WaitForAssertion(
            () => Assert.Equal("1", rendered.Find("[data-testid='automation-tab-runs-count']").TextContent.Trim()), TestTimeouts.Default);

        // Act
        Permissions.CannotRead.Add(_rule.TryGetRegisteredSubject()!.TryGetProperty(nameof(AutomationRule.LastRunMessage))!);
        Permissions.RaiseChanged();

        // Assert
        rendered.WaitForAssertion(
            () => Assert.Empty(rendered.FindAll("[data-testid='automation-tab-runs-count']")), TestTimeouts.Default);
    }
}
