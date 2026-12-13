using System.Collections.Immutable;
using System.Text.Json;
using HomeBlaze.Abstractions;
using HomeBlaze.AI.Agents;
using HomeBlaze.AI.Mcp;
using HomeBlaze.AI.Tests.Mcp;
using HomeBlaze.Authorization;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components;
using HomeBlaze.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Mcp.Abstractions;
using Namotion.Interceptor.Mcp.Tools;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Xunit;

namespace HomeBlaze.AI.Tests.Agents;

/// <summary>
/// Who may chat with an agent and read its shared history: a role that names the opt-in tag agent-chat, or the
/// administrator setting; the turn always runs with the agent's roles.
/// </summary>
public class AgentChatPermissionTests
{
    private const string Finding = "The freezer door is open.";

    /// <summary>The recipe role of the documentation: chat with every agent and read its history.</summary>
    internal static readonly AuthorizationRole AgentChatRole = new()
    {
        Name = "agent-chat",
        Allow = [new PermissionRule { Tags = [MemberTags.AgentChat], Actions = [PermissionAction.Read, AuthorizationActions.Execute] }]
    };

    // Every action on every member, with no rule that names an opt-in tag.
    private static readonly AuthorizationRole AllowAllWithoutTags = new()
    {
        Name = "allow-all-without-tags",
        Allow = [new PermissionRule { Actions = AuthorizationActions.All }]
    };

    [Fact]
    public async Task WhenAnOperatorReadsLastAnalysisOrItsHistory_ThenItIsDenied()
    {
        // Arrange
        await using var test = await StartAsync(agentRoles: [BuiltInRoles.OperatorName]);
        var agent = test.Agent.TryGetRegisteredSubject()!;
        var lastAnalysis = agent.TryGetProperty(nameof(LlmAgent.LastAnalysis))!;
        lastAnalysis.SetValue(Finding);
        var person = CreatePerson(test, [BuiltInRoles.OperatorName]);

        // Act
        var reading = ValueReader.ReadResolved(new SubjectPathResolver(((IInterceptorSubject)test.Root).Context, () => test.Root), lastAnalysis, null, null, person);

        // Assert
        Assert.True(reading.IsMissing);
        Assert.False(person.CanRead(lastAnalysis));
        Assert.False(person.CanReadHistory(lastAnalysis));
        Assert.False(person.CanInvoke(test.Agent, nameof(LlmAgent.ChatAsync)));
        Assert.False(person.CanInvoke(agent.TryGetProperty(LlmAgent.NewConversationMemberName)!));
        Assert.True(person.CanRead(agent.TryGetProperty(nameof(LlmAgent.Instructions))!));
    }

    [Fact]
    public async Task WhenAReaderWithAgentChatChats_ThenTheTurnRunsWithTheAgentsRoles()
    {
        // Arrange
        await using var test = await StartAsync(agentRoles: [BuiltInRoles.OperatorName]);
        var temperature = test.Root.TryGetRegisteredSubject()!.TryGetProperty(nameof(AgentTestRoot.Temperature))!;
        var person = CreatePerson(test, [BuiltInRoles.ReaderName, AgentChatRole.Name]);
        var chat = test.Agent.TryGetMethodMember(nameof(LlmAgent.ChatAsync))!;

        // Act
        var result = await person.TryInvokeAsync(chat, ["Hello"], serviceProvider: null, CancellationToken.None);

        // Assert
        Assert.Equal(PermittedOperationOutcome.Completed, result.Outcome);
        Assert.Equal(["Hello", "[quiet] nothing new"], test.Agent.Timeline.Entries.Select(entry => entry.Text));
        var turnPolicy = ((TestAgentToolSource)test.Services.ToolSource).LastAccessPolicy!;
        Assert.True(turnPolicy.IsAllowed(temperature, McpAccessActions.Write));
        Assert.False(person.CanWrite(temperature));
        Assert.True(person.CanRead(test.Agent.TryGetRegisteredSubject()!.TryGetProperty(nameof(LlmAgent.LastAnalysis))!));
    }

    [Fact]
    public async Task WhenAnAdministratorOpensAnAgent_ThenTheyChatAndReadItsHistoryWithoutARoleNamingAgentChat()
    {
        // Arrange
        await using var test = await StartAsync(agentRoles: [BuiltInRoles.OperatorName], AllowAllWithoutTags);
        var lastAnalysis = test.Agent.TryGetRegisteredSubject()!.TryGetProperty(nameof(LlmAgent.LastAnalysis))!;

        // Act
        var administrator = PrincipalPermissions.Create(test.Services.AuthorizationService, [], PrincipalKind.Person, isAdministrator: true);
        var everything = CreatePerson(test, [AllowAllWithoutTags.Name]);

        // Assert
        Assert.True(administrator.CanInvoke(test.Agent, nameof(LlmAgent.ChatAsync)));
        Assert.True(administrator.CanReadHistory(lastAnalysis));
        Assert.False(everything.CanInvoke(test.Agent, nameof(LlmAgent.ChatAsync)));
        Assert.False(everything.CanRead(lastAnalysis));
    }

    [Fact]
    public async Task WhenARoleNamesAgentChatWithThePathOfOneAgent_ThenOnlyThatAgentIsChattedWith()
    {
        // Arrange
        var houseAssistantChat = new AuthorizationRole
        {
            Name = "house-assistant-chat",
            Allow = [new PermissionRule { Paths = ["Agent/**"], Tags = [MemberTags.AgentChat], Actions = [PermissionAction.Read, AuthorizationActions.Execute] }]
        };
        await using var test = await StartAsync(agentRoles: [BuiltInRoles.ReaderName], houseAssistantChat);
        var otherAgent = AgentTestContext.CreateAgent(test.Services);
        test.Root.Children = new Dictionary<string, IInterceptorSubject>(test.Root.Children) { ["Other"] = otherAgent };
        var person = CreatePerson(test, [BuiltInRoles.ReaderName, houseAssistantChat.Name]);

        // Act
        var canChatWithAgent = person.CanInvoke(test.Agent, nameof(LlmAgent.ChatAsync));
        var canChatWithOtherAgent = person.CanInvoke(otherAgent, nameof(LlmAgent.ChatAsync));

        // Assert
        Assert.True(canChatWithAgent);
        Assert.False(canChatWithOtherAgent);
    }

    [Fact]
    public async Task WhenAVisitorHoldsAgentChat_ThenTheAgentIsUnreachable()
    {
        // Arrange
        await using var test = await StartAsync(agentRoles: [BuiltInRoles.ReaderName]);
        var agent = test.Agent.TryGetRegisteredSubject()!;

        // Act
        var visitor = PrincipalPermissions.Create(
            test.Services.AuthorizationService, [BuiltInRoles.OperatorName, AgentChatRole.Name], PrincipalKind.Anonymous, isAdministrator: false);

        // Assert
        Assert.False(visitor.IsVisible(agent));
        Assert.False(visitor.CanInvoke(test.Agent, nameof(LlmAgent.ChatAsync)));
        Assert.False(visitor.CanRead(agent.TryGetProperty(nameof(LlmAgent.Instructions))!));
        Assert.False(visitor.CanRead(agent.TryGetProperty(nameof(LlmAgent.LastAnalysis))!));
        Assert.True(visitor.CanRead(test.Root.TryGetRegisteredSubject()!.TryGetProperty(nameof(AgentTestRoot.Temperature))!));
    }

    [Fact]
    public async Task WhenAnAgentInvokesChatThroughInvokeOperation_ThenItIsRefused()
    {
        // Arrange
        var (root, agent, services) = CreateGraph();
        var policy = McpAuthorization.GetAccessPolicy(services.GetRequiredService<AuthorizationService>(), [BuiltInRoles.OperatorName, AgentChatRole.Name]);
        var configuration = HomeBlazeMcpConfigurationFactory.Create(services, () => root, policy);
        var invokeOperation = new McpToolFactory(root, configuration).CreateTools().Single(tool => tool.Name == HomeBlazeMcpToolProvider.InvokeOperationToolName);

        // Act
        var result = JsonSerializer.SerializeToElement(await invokeOperation.Handler(
            JsonSerializer.SerializeToElement(new { path = "/Agent", method = "Chat", parameters = new { message = "Unlock the door." } }),
            CancellationToken.None));

        // Assert
        Assert.Equal("Subject not found.", result.GetProperty("error").GetString());
        Assert.Empty(agent.Timeline.Entries);
    }

    [Fact]
    public async Task WhenAnyRegisteredMemberOfAnAgentIsTagged_ThenEveryMemberThatIsNotConfigurationCarriesAgentChat()
    {
        // Arrange
        await using var test = await StartAsync(agentRoles: [BuiltInRoles.OperatorName]);
        var agent = test.Agent.TryGetRegisteredSubject()!;
        // Metadata of the agent and of a property, which a store adds once metadata is written.
        var metadata = ImmutableDictionary<string, JsonElement>.Empty;
        agent.AddProperty(KnownAttributes.Metadata, metadata.GetType(), _ => metadata, null);
        agent.TryGetProperty(nameof(LlmAgent.Status))!.AddAttribute(KnownAttributes.Metadata, metadata.GetType(), _ => metadata, null);
        var tagProvider = new HomeBlazeMemberTagProvider();

        // Act
        var members = agent.Properties.Select(member => (Member: member, Tags: tagProvider.GetTags(member))).ToList();

        // Assert
        Assert.Contains(members, item => item.Member.Name == "Chat");
        Assert.Contains(members, item => item.Member.Name == nameof(LlmAgent.Title));
        Assert.Contains(members, item => item.Member.IsAttribute);
        Assert.Contains(members, item => item.Member.Name == KnownAttributes.Metadata);
        Assert.Contains(members, item => item.Tags.Contains(MemberTags.Configuration));
        Assert.All(members, item => Assert.True(
            item.Tags.Contains(MemberTags.Configuration) != item.Tags.Contains(MemberTags.AgentChat),
            $"{item.Member.Name}: {string.Join(", ", item.Tags)}"));
    }

    private static Task<AgentTestContext<FakeProvider>> StartAsync(string[] agentRoles, params AuthorizationRole[] customRoles) =>
        AgentTestContext.StartAsync(
            agent => agent.Roles = agentRoles,
            options: new AgentTestOptions { HasMethodProperties = true, CustomRoles = [AgentChatRole, .. customRoles] });

    private static PrincipalPermissions CreatePerson(AgentTestContext<FakeProvider> test, string[] roles) =>
        PrincipalPermissions.Create(test.Services.AuthorizationService, roles, PrincipalKind.Person, isAdministrator: false);

    // An agent that is not started, under /Agent of a graph whose authorization knows the role agent-chat.
    private static (AgentTestRoot Root, LlmAgent Agent, IServiceProvider Services) CreateGraph()
    {
        var context = AgentTestContext.CreateContext(withMethodProperties: true);
        var root = new AgentTestRoot(context);
        context.AddService<ISubjectPathResolver>(new SubjectPathResolver(context, () => root));
        var agentServices = AgentTestContext.CreateServices(root);
        var agent = AgentTestContext.CreateAgent(agentServices);
        var authorization = new Authorization.Authorization();
        authorization.ReplaceRoles([AgentChatRole]);
        root.Children = new Dictionary<string, IInterceptorSubject> { ["Agent"] = agent, ["Authorization"] = authorization };

        var services = new ServiceCollection()
            .AddSingleton(new SubjectTypeRegistry(new TypeProvider()))
            .AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance)
            .AddSingleton<IInterceptorSubjectContext>(context)
            .AddSingleton(agentServices.AuthorizationService)
            .AddSingleton<IMcpClientAccess>(new TestMcpClientAccess(BuiltInRoles.ReaderName))
            .BuildServiceProvider();
        return (root, agent, services);
    }
}
