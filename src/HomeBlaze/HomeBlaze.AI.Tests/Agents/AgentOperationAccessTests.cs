using System.Collections.Immutable;
using System.Text.Json;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.AI.Agents;
using HomeBlaze.AI.Mcp;
using HomeBlaze.AI.Tests.Mcp;
using HomeBlaze.Authorization;
using HomeBlaze.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Mcp;
using Namotion.Interceptor.Mcp.Tools;
using Namotion.Interceptor.Registry;
using Xunit;

namespace HomeBlaze.AI.Tests.Agents;

public class AgentOperationAccessTests
{
    [Theory]
    [InlineData("RunNow", true)]
    [InlineData("NewConversation", true)]
    [InlineData("RunNow", false)]
    [InlineData("NewConversation", false)]
    public async Task WhenAnAgentOrAnExternalClientCallsAnOperationOfAnAgent_ThenTheAgentIsNotFound(string methodName, bool isAgent)
    {
        // Arrange
        var (root, agent, services) = CreateGraph();
        var invokeOperation = CreateTools(services, root, isAgent)["invoke_operation"];

        // Act
        var result = JsonSerializer.SerializeToElement(await invokeOperation.Handler(
            JsonSerializer.SerializeToElement(new { path = "/Agent", method = methodName }), CancellationToken.None));

        // Assert
        Assert.Equal("Subject not found.", result.GetProperty("error").GetString());
        Assert.Empty(agent.Timeline.Entries);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhenAnAgentOrAnExternalClientListsTheMethodsOfAnAgent_ThenTheAgentIsNotFound(bool isAgent)
    {
        // Arrange
        var (root, _, services) = CreateGraph();
        var listMethods = CreateTools(services, root, isAgent)["list_methods"];

        // Act
        var result = JsonSerializer.SerializeToElement(await listMethods.Handler(
            JsonSerializer.SerializeToElement(new { path = "/Agent" }), CancellationToken.None));

        // Assert
        Assert.Equal("Subject not found.", result.GetProperty("error").GetString());
    }

    [Fact]
    public async Task WhenAnExternalClientReadsAnAgent_ThenItIsNotFound()
    {
        // Arrange
        var (root, _, services) = CreateGraph();
        var tools = CreateTools(services, root, isAgent: false);

        // Act
        var browse = JsonSerializer.SerializeToElement(await tools["browse"].Handler(
            JsonSerializer.SerializeToElement(new { path = "/Agent", format = "json" }), CancellationToken.None));
        var getProperty = JsonSerializer.SerializeToElement(await tools["get_property"].Handler(
            JsonSerializer.SerializeToElement(new { path = "/Agent/Status" }), CancellationToken.None));
        var rootBrowse = JsonSerializer.SerializeToElement(await tools["browse"].Handler(
            JsonSerializer.SerializeToElement(new { format = "json", depth = 1 }), CancellationToken.None));

        // Assert
        Assert.StartsWith("Path not found", browse.GetProperty("error").GetString());
        Assert.StartsWith("Path not found", getProperty.GetProperty("error").GetString());
        Assert.False(rootBrowse.GetProperty("result").GetProperty("properties").TryGetProperty("Agent", out _));
        Assert.Equal(0, rootBrowse.GetProperty("subjectCount").GetInt32());
    }

    private static (AgentTestRoot Root, LlmAgent Agent, IServiceProvider Services) CreateGraph(params Type[] types)
    {
        var context = AgentTestContext.CreateContext(withMethodProperties: true);
        var root = new AgentTestRoot(context);
        context.AddService<ISubjectPathResolver>(new SubjectPathResolver(context, () => root));
        var agentServices = AgentTestContext.CreateServices(root);
        var agent = AgentTestContext.CreateAgent(agentServices);
        root.Children = new Dictionary<string, IInterceptorSubject> { ["Agent"] = agent };

        var typeProvider = new TypeProvider();
        typeProvider.AddTypes(types);
        var services = new ServiceCollection()
            .AddSingleton(typeProvider)
            .AddSingleton(new SubjectTypeRegistry(typeProvider))
            .AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance)
            .AddSingleton<IInterceptorSubjectContext>(context)
            .AddSingleton(agentServices.AuthorizationService)
            .BuildServiceProvider();
        return (root, agent, services);
    }

    // The tools of an agent holding operator, or of the external MCP server.
    private static Dictionary<string, McpToolInfo> CreateTools(IServiceProvider services, AgentTestRoot root, bool isAgent)
    {
        var configuration = isAgent
            ? HomeBlazeMcpConfigurationFactory.Create(services, () => root, isReadOnly: false, McpAuthorization.GetAccessPolicy(services.GetRequiredService<AuthorizationService>(), [BuiltInRoles.OperatorName]))
            : McpBuilderExtensions.CreateServerConfiguration(services, () => root, isReadOnly: false);
        return new McpToolFactory(root, configuration).CreateTools().ToDictionary(tool => tool.Name);
    }
}
