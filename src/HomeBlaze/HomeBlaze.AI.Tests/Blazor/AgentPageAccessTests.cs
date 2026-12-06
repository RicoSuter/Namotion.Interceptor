using Bunit;
using HomeBlaze.Components.Abstractions.Access;
using HomeBlaze.AI.Agents;
using HomeBlaze.AI.Blazor;
using HomeBlaze.AI.Tests.Agents;
using HomeBlaze.Components.Abstractions.TimeZones;
using HomeBlaze.Components.Tests.Access;
using HomeBlaze.Authorization;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Services.Lifecycle;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Lifecycle;
using Xunit;

namespace HomeBlaze.AI.Tests.Blazor;

public sealed class AgentPageAccessTests : WidgetAccessTestBase
{

    private readonly LlmAgent _agent;

    public AgentPageAccessTests()
    {
        Permissions.HeldRoles.Add(BuiltInRoles.EverythingName);

        var context = InterceptorSubjectContext.Create()
            .WithFullPropertyTracking()
            .WithRegistry()
            .WithLifecycle()
            .WithService<ILifecycleHandler>(
                () => new MethodPropertyInitializer(),
                handler => handler is MethodPropertyInitializer);
        var root = new AgentTestRoot(context);
        var services = AgentTestContext.CreateServices(root);
        _agent = new LlmAgent(services, NullLogger<LlmAgent>.Instance);
        root.Children = new Dictionary<string, IInterceptorSubject> { ["Agent"] = _agent };

        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton(services.AuthorizationService);
        Services.AddSingleton<ITimeZoneDisplay, TimeZoneDisplayService>();
    }

    [Fact]
    public void WhenTheUserMayRunTheAgent_ThenRunNowIsEnabled()
    {
        // Act
        var page = Render<AgentPage>(parameters => parameters.Add(component => component.Subject, _agent));

        // Assert
        Assert.False(page.Find("[data-testid='agent-run-now']").HasAttribute("disabled"));
        Assert.False(page.Find("[data-testid='agent-run-now-icon']").HasAttribute("disabled"));
        Assert.False(page.Find("[data-testid='agent-new-conversation']").HasAttribute("disabled"));
        Assert.Empty(page.FindAll($"[title='{AccessDeniedTexts.Tooltip}']"));
    }

    [Fact]
    public void WhenTheUserMayNotAdministerRunNow_ThenRunNowIsDisabledWithTheReason()
    {
        // Arrange: Run Now requires administration.
        Permissions.CannotAdminister.Add(_agent.TryGetRegisteredProperty("RunNow")!);

        // Act
        var page = Render<AgentPage>(parameters => parameters.Add(component => component.Subject, _agent));

        // Assert
        var runNow = page.Find("[data-testid='agent-run-now']");
        Assert.True(runNow.HasAttribute("disabled"));
        Assert.Equal(AccessDeniedTexts.Tooltip, runNow.GetAttribute("title"));
        Assert.True(page.Find("[data-testid='agent-run-now-icon']").HasAttribute("disabled"));
    }

    [Fact]
    public void WhenTheUserMayNotStartANewConversation_ThenItIsDisabledWithTheReason()
    {
        // Arrange
        Permissions.CannotInvoke.Add(_agent.TryGetRegisteredProperty("NewConversation")!);

        // Act
        var page = Render<AgentPage>(parameters => parameters.Add(component => component.Subject, _agent));

        // Assert
        var newConversation = page.Find("[data-testid='agent-new-conversation']");
        Assert.True(newConversation.HasAttribute("disabled"));
        Assert.Equal(AccessDeniedTexts.Tooltip, newConversation.GetAttribute("title"));
        Assert.True(page.Find("[data-testid='agent-new-conversation-icon']").HasAttribute("disabled"));
        Assert.False(page.Find("[data-testid='agent-run-now']").HasAttribute("disabled"));
    }

    [Fact]
    public void WhenTheRolesOfTheUserChange_ThenRunNowFollows()
    {
        // Arrange
        var page = Render<AgentPage>(parameters => parameters.Add(component => component.Subject, _agent));

        // Act
        Permissions.CannotAdminister.Add(_agent.TryGetRegisteredProperty("RunNow")!);
        Permissions.RaiseChanged();

        // Assert
        page.WaitForAssertion(() => Assert.True(page.Find("[data-testid='agent-run-now']").HasAttribute("disabled")));
    }

    [Fact]
    public void WhenTheRolesOfTheAgentChangeWhileItsPageIsOpen_ThenTheActivityAndTheMemoryFollow()
    {
        // Arrange
        Permissions.HeldRoles.Clear();
        Permissions.HeldRoles.Add(BuiltInRoles.OperatorName);
        _agent.Roles = [BuiltInRoles.OperatorName];
        var page = Render<AgentPage>(parameters => parameters.Add(component => component.Subject, _agent));
        page.FindAll(".mud-tab").First(tab => tab.TextContent.Contains("Activity", StringComparison.Ordinal)).Click();
        var refusedBefore = page.FindAll("[data-testid='agent-activity-refusal']").Count;

        // Act
        _agent.Roles = [BuiltInRoles.EverythingName];

        // Assert
        Assert.Equal(0, refusedBefore);
        page.WaitForAssertion(() => Assert.Single(page.FindAll("[data-testid='agent-activity-refusal']")));
        page.FindAll(".mud-tab").First(tab => tab.TextContent.Contains("Memory", StringComparison.Ordinal)).Click();
        page.WaitForAssertion(() =>
        {
            Assert.Single(page.FindAll("[data-testid='agent-memory-tab-refusal']"));
            Assert.True(page.Find("[data-testid='agent-new-conversation']").HasAttribute("disabled"));
        });
    }
}
