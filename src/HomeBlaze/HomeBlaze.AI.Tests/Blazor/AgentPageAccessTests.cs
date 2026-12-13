using Bunit;
using HomeBlaze.Components.Abstractions.Access;
using HomeBlaze.AI.Agents;
using HomeBlaze.AI.Blazor;
using HomeBlaze.AI.Tests.Agents;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components.Abstractions.TimeZones;
using HomeBlaze.Components.Tests.Access;
using HomeBlaze.Services.Lifecycle;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.AI.Tests.Blazor;

public sealed class AgentPageAccessTests : WidgetAccessTestBase
{
    private readonly LlmAgent _agent;

    public AgentPageAccessTests()
    {
        Permissions.IsFullAdministrator = true;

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
        Permissions.CannotAdminister.Add(_agent.TryGetRegisteredProperty(nameof(LlmAgent.RunNow))!);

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
        Permissions.CannotInvoke.Add(_agent.TryGetRegisteredProperty(LlmAgent.NewConversationMemberName)!);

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
        Permissions.CannotAdminister.Add(_agent.TryGetRegisteredProperty(nameof(LlmAgent.RunNow))!);
        Permissions.RaiseChanged();

        // Assert
        page.WaitForAssertion(() => Assert.True(page.Find("[data-testid='agent-run-now']").HasAttribute("disabled")));
    }

    [Fact]
    public void WhenAgentChatIsTakenAwayWhileThePageIsOpen_ThenTheActivityAndTheMemoryFollow()
    {
        // Arrange
        var page = Render<AgentPage>(parameters => parameters.Add(component => component.Subject, _agent));
        page.FindAll(".mud-tab").First(tab => tab.TextContent.Contains("Activity", StringComparison.Ordinal)).Click();
        var refusedBefore = page.FindAll("[data-testid='agent-activity-refusal']").Count;

        // Act
        Permissions.CannotInvoke.Add(_agent.TryGetMethodMember(nameof(LlmAgent.ChatAsync))!);
        Permissions.CannotInvoke.Add(_agent.TryGetRegisteredProperty(LlmAgent.NewConversationMemberName)!);
        Permissions.RaiseChanged();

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
