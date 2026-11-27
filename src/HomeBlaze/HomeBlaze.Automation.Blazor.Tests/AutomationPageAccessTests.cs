using Bunit;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Automation.Blazor.Tests.Testing;
using HomeBlaze.Components.Abstractions.TimeZones;
using HomeBlaze.Components.Tests.Access;
using HomeBlaze.Services;
using HomeBlaze.Services.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;

namespace HomeBlaze.Automation.Blazor.Tests;

public sealed class AutomationPageAccessTests : BunitContext, IAsyncLifetime
{
    private readonly TestUserPermissions _permissions = new();
    private readonly Automation _automation;
    private readonly AutomationRule _rule;

    public AutomationPageAccessTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddMudServices(options => options.PopoverOptions.CheckForPopoverProvider = false);
        Services.AddSingleton<ITimeZoneDisplay, TimeZoneDisplayService>();
        Services.AddSingleton(TimeProvider.System);
        Services.AddSingleton(new SubjectPathResolver(InterceptorSubjectContext.Create(), () => null));
        Services.AddSingleton(new SubjectComponentRegistry(new TypeProvider()));
        Services.AddSingleton<IUserPermissions>(_permissions);

        _rule = new AutomationRule { Name = "Retract blinds" };
        SetRunProperty(_rule, nameof(AutomationRule.RunCount), 1L);
        SetRunProperty(_rule, nameof(AutomationRule.LastRunOutcome), AutomationRunOutcome.Succeeded);
        SetRunProperty(_rule, nameof(AutomationRule.LastRunMessage), "Ran /Blinds/Close()");
        _automation = TestAutomations.Create(created => created.Rules = new Dictionary<string, AutomationRule> { ["retract"] = _rule });
        ((IInterceptorSubject)_automation).Context.AddFallbackContext(InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry());
    }

    public Task InitializeAsync() => Task.CompletedTask;

    // MudBlazor's services only dispose asynchronously, which xUnit 2 calls through IAsyncLifetime alone.
    async Task IAsyncLifetime.DisposeAsync() => await DisposeAsync();

    // The run properties are set by the runtime only, so a test sets them through the property metadata of the subject.
    private static void SetRunProperty(AutomationRule rule, string propertyName, object? value) =>
        ((IInterceptorSubject)rule).Properties[propertyName].SetValue!(rule, value);

    [Fact]
    public void WhenTheViewerLosesTheRightToReadTheRunsAfterTheyLoaded_ThenThePageNoLongerListsThem()
    {
        // Arrange
        var rendered = Render<AutomationPage>(parameters => parameters.Add(page => page.Subject, _automation));
        rendered.WaitForAssertion(
            () => Assert.Equal("1", rendered.Find("[data-testid='automation-tab-runs-count']").TextContent.Trim()), TestTimeouts.Default);

        // Act
        _permissions.CannotRead.Add(_rule.TryGetRegisteredSubject()!.TryGetProperty(nameof(AutomationRule.LastRunMessage))!);
        _permissions.RaiseChanged();

        // Assert
        rendered.WaitForAssertion(
            () => Assert.Empty(rendered.FindAll("[data-testid='automation-tab-runs-count']")), TestTimeouts.Default);
    }
}
