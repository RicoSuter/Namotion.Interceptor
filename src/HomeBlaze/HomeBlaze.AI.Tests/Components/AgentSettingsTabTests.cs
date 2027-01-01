using Bunit;
using HomeBlaze.AI.Agents;
using HomeBlaze.AI.Components;
using HomeBlaze.AI.Tests.Agents;
using HomeBlaze.Authorization;
using HomeBlaze.Components.Tests.Access;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;
using Xunit;

namespace HomeBlaze.AI.Tests.Components;

public sealed class AgentSettingsTabTests : WidgetAccessTestBase
{
    private const string Instructions = "Watch the freezer and tell the family when its door stays open.";

    private const string WatchPath = "/Devices/Freezer";

    private const string ProviderPath = "/Services/Anthropic";

    private readonly AgentTestRoot _root = new(AgentTestContext.CreateContext());
    private readonly AgentServices _services;

    public AgentSettingsTabTests()
    {
        _services = AgentTestContext.CreateServices(_root);
        Services.AddSingleton(_services.AuthorizationService);
    }

    [Fact]
    public void WhenTheAgentHasRoles_ThenTheSettingsShowThem()
    {
        // Arrange
        var agent = AddAgent([BuiltInRoles.ReaderName, BuiltInRoles.OperatorName]);

        // Act
        var component = Render<AgentSettingsTab>(parameters => parameters.Add(tab => tab.Agent, agent));

        // Assert
        var roles = component.Find("[data-testid='agent-settings-roles']");
        Assert.Contains(BuiltInRoles.ReaderName, roles.TextContent);
        Assert.Contains(BuiltInRoles.OperatorName, roles.TextContent);
        Assert.Empty(component.FindAll("[data-testid='agent-settings-roles-error']"));
        Assert.Contains(Instructions, component.Find("[data-testid='agent-settings-instructions']").TextContent);
        Assert.Contains(WatchPath, component.Find("[data-testid='agent-settings-watch-paths']").TextContent);
        Assert.Contains(ProviderPath, component.Find("[data-testid='agent-settings-provider']").TextContent);
    }

    [Fact]
    public void WhenTheRolesCannotBeUsed_ThenTheSettingsShowWhy()
    {
        // Arrange
        var agent = AddAgent([BuiltInRoles.ReaderName, "Ghost"]);

        // Act
        var component = Render<AgentSettingsTab>(parameters => parameters.Add(tab => tab.Agent, agent));

        // Assert
        Assert.Contains("Ghost", component.Find("[data-testid='agent-settings-roles']").TextContent);
        var error = component.Find("[data-testid='agent-settings-roles-error']").TextContent;
        Assert.Contains("Ghost", error);
        Assert.Contains("denied everything", error);
    }

    [Fact]
    public void WhenTheViewerCannotReadTheAgentsInstructions_ThenTheSettingsTabHidesThem()
    {
        // Arrange: the roles of the agent cannot be used either, so their error would name them.
        var agent = AddAgent(["Ghost"]);
        agent.AllowedTools = ["web_search"];
        foreach (var name in new[] { nameof(LlmAgent.Instructions), nameof(LlmAgent.WatchPaths), nameof(LlmAgent.Roles), nameof(LlmAgent.ProviderPath), nameof(LlmAgent.AllowedTools) })
        {
            Permissions.CannotRead.Add(Member(agent, name));
        }

        // Act
        var component = Render<AgentSettingsTab>(parameters => parameters.Add(tab => tab.Agent, agent));

        // Assert
        Assert.DoesNotContain(Instructions, component.Markup);
        Assert.DoesNotContain(WatchPath, component.Markup);
        Assert.DoesNotContain("Ghost", component.Markup);
        Assert.DoesNotContain(ProviderPath, component.Markup);
        Assert.DoesNotContain("memory only", component.Find("[data-testid='agent-settings-tools']").TextContent);
        Assert.DoesNotContain("web_search", component.Find("[data-testid='agent-settings-web-tools']").TextContent);
        Assert.Empty(component.FindAll("[data-testid='agent-settings-roles-error']"));
        Assert.Contains("Tool calls per turn", component.Markup);
    }

    [Fact]
    public void WhenTheViewerCannotReadTheAgentsRoles_ThenTheSettingsTabHidesItsGraphToolsAndTheWarning()
    {
        // Arrange
        var agent = AddAgent([BuiltInRoles.OperatorName]);
        agent.AllowedTools = ["web_search"];
        Permissions.CannotRead.Add(Member(agent, nameof(LlmAgent.Roles)));

        // Act
        var component = Render<AgentSettingsTab>(parameters => parameters.Add(tab => tab.Agent, agent));

        // Assert
        Assert.DoesNotContain("invoke_operation", component.Find("[data-testid='agent-settings-tools']").TextContent);
        Assert.Contains("web_search", component.Find("[data-testid='agent-settings-web-tools']").TextContent);
        Assert.Empty(component.FindAll("[data-testid='agent-settings-web-warning']"));
    }

    [Fact]
    public void WhenTheAgentHoldsOperatorAndAWebTool_ThenTheSettingsShowItsGraphToolsAndTheActingWarning()
    {
        // Arrange
        var agent = AddAgent([BuiltInRoles.OperatorName]);
        agent.AllowedTools = ["web_search"];

        // Act
        var component = Render<AgentSettingsTab>(parameters => parameters.Add(tab => tab.Agent, agent));

        // Assert
        var tools = component.Find("[data-testid='agent-settings-tools']").TextContent;
        Assert.Contains("invoke_operation", tools);
        Assert.Contains("edit_markdown", tools);
        Assert.Contains("web_search", component.Find("[data-testid='agent-settings-web-tools']").TextContent);
        Assert.Equal(AgentToolOptions.ActingWarning, component.Find("[data-testid='agent-settings-web-warning']").TextContent.Trim());
    }

    [Fact]
    public void WhenTheAgentHoldsReaderWithoutAWebTool_ThenTheSettingsShowNoStateChangingToolAndNoWarning()
    {
        // Arrange
        var agent = AddAgent([BuiltInRoles.ReaderName]);

        // Act
        var component = Render<AgentSettingsTab>(parameters => parameters.Add(tab => tab.Agent, agent));

        // Assert
        var tools = component.Find("[data-testid='agent-settings-tools']").TextContent;
        Assert.Contains("get_property", tools);
        Assert.DoesNotContain("set_property", tools);
        Assert.DoesNotContain("invoke_operation", tools);
        Assert.Empty(component.FindAll("[data-testid='agent-settings-web-warning']"));
    }

    private LlmAgent AddAgent(string[] roles)
    {
        var agent = new LlmAgent(_services, NullLogger<LlmAgent>.Instance)
        {
            Roles = roles,
            Instructions = Instructions,
            WatchPaths = [WatchPath],
            ProviderPath = ProviderPath
        };
        _root.Children = new Dictionary<string, IInterceptorSubject> { ["Agent"] = agent };
        return agent;
    }
}
