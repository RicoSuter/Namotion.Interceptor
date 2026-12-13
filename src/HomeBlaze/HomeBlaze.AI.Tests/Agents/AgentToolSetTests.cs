using System.Text.Json;
using HomeBlaze.AI.Agents;
using HomeBlaze.AI.Mcp;
using HomeBlaze.AI.Tests.Mcp;
using HomeBlaze.Authorization;
using HomeBlaze.Storage.Files;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Mcp;
using Xunit;

namespace HomeBlaze.AI.Tests.Agents;

public class AgentToolSetTests
{
    private static McpToolInfo Tool(string name) => new()
    {
        Name = name,
        Description = name,
        InputSchema = JsonSerializer.SerializeToElement(new { type = "object" }),
        Handler = (_, _) => Task.FromResult<object?>(new { tool = name })
    };

    private static readonly McpToolInfo MemoryTool = Tool("update_memory");

    // The policy of the role over an empty graph, with the custom roles.
    private static AuthorizationPolicy GetPolicy(string roleName, params AuthorizationRole[] customRoles) =>
        TestAccessPolicies.CreatePolicy(
            roleName, new AgentTestRoot(InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry()), customRoles);

    [Fact]
    public void WhenCreatingWithAllowedTools_ThenOnlyThoseAndUpdateMemoryAreAvailable()
    {
        // Act
        var toolSet = AgentToolSet.Create([Tool("browse"), Tool("set_property")], ["browse"], MemoryTool, maxToolCalls: 5, progress: null);

        // Assert
        Assert.Equal(["browse", "update_memory"], toolSet.Tools.Select(tool => tool.Name));
    }

    [Fact]
    public void WhenOnlyRemovedToolNamesAreAllowed_ThenOnlyUpdateMemoryIsAvailable()
    {
        // Arrange
        var availableTools = new[] { Tool("browse"), Tool("invoke_query"), Tool("invoke_operation") };

        // Act
        var toolSet = AgentToolSet.Create(availableTools, ["invoke_method", "read_file"], MemoryTool, maxToolCalls: 5, progress: null);

        // Assert
        Assert.Equal(["update_memory"], toolSet.Tools.Select(tool => tool.Name));
    }

    [Theory]
    [InlineData(new[] { "browse" }, true)]
    [InlineData(new[] { "browse", "invoke_operation" }, false)]
    [InlineData(new[] { "browse", "invoke_query" }, true)]
    [InlineData(new[] { "set_property" }, false)]
    [InlineData(new[] { "browse", "edit_markdown" }, false)]
    [InlineData(new[] { "write_markdown" }, false)]
    [InlineData(new[] { "create_markdown" }, false)]
    public void WhenCheckingToolNames_ThenStateChangingToolsDisableReadOnly(string[] toolNames, bool expected)
    {
        // Act
        var isReadOnly = AgentToolNames.IsReadOnly(toolNames);

        // Assert
        Assert.Equal(expected, isReadOnly);
    }

    [Fact]
    public void WhenAnAgentHoldsReader_ThenItGetsReadToolsAndUpdateMemoryOnly()
    {
        // Arrange
        var policy = GetPolicy(BuiltInRoles.ReaderName);

        // Act
        var tools = AgentToolNames.Derive(policy, webTools: []);

        // Assert
        Assert.Equal(
            ["browse", "search", "search_markdown", "get_property", "list_types", "list_methods", "invoke_query", "get_property_history", "update_memory"],
            tools);
        Assert.True(AgentToolNames.IsReadOnly(tools));
        Assert.False(AgentToolNames.HasMarkdownTool(tools));
    }

    [Fact]
    public void WhenAnAgentHoldsOperator_ThenItGetsInvokeOperationSetPropertyAndPageTools()
    {
        // Arrange
        var policy = GetPolicy(BuiltInRoles.OperatorName);

        // Act
        var tools = AgentToolNames.Derive(policy, webTools: []);

        // Assert
        Assert.Equal(
            ["browse", "search", "search_markdown", "get_property", "list_types", "list_methods", "invoke_query", "get_property_history",
             "set_property", "invoke_operation", "edit_markdown", "write_markdown", "update_memory"],
            tools);
        Assert.DoesNotContain(HomeBlazeMarkdownToolProvider.CreateMarkdownToolName, tools);
        Assert.False(AgentToolNames.IsReadOnly(tools));
        Assert.True(AgentToolNames.HasMarkdownTool(tools));
    }

    [Fact]
    public void WhenARoleOnlyRunsThePageOperations_ThenItGetsInvokeOperationAndThePageToolsButNoSetProperty()
    {
        // Arrange
        var policy = GetPolicy("page-editor", new AuthorizationRole
        {
            Name = "page-editor",
            Includes = [BuiltInRoles.ReaderName],
            Allow =
            [
                new PermissionRule
                {
                    Paths = ["**/ReplaceText", "**/ReplaceContent"],
                    Types = [typeof(MarkdownFile).FullName!],
                    Actions = [PermissionAction.Read, AuthorizationActions.Execute]
                }
            ]
        });

        // Act
        var tools = AgentToolNames.Derive(policy, webTools: []);

        // Assert
        Assert.Contains(HomeBlazeMcpToolProvider.InvokeOperationToolName, tools);
        Assert.Contains(HomeBlazeMarkdownToolProvider.EditMarkdownToolName, tools);
        Assert.Contains(HomeBlazeMarkdownToolProvider.WriteMarkdownToolName, tools);
        Assert.DoesNotContain("set_property", tools);
    }

    [Fact]
    public void WhenTheRolesCannotBeUsed_ThenOnlyUpdateMemoryAndTheWebToolsStay()
    {
        // Act
        var tools = AgentToolNames.Derive(AuthorizationPolicy.DenyAll, webTools: ["web_fetch", "browse"]);

        // Assert
        Assert.Equal(["update_memory", "web_fetch"], tools);
    }

    [Fact]
    public async Task WhenTheBudgetIsExhausted_ThenFurtherCallsReturnAnErrorWithoutRunningTheTool()
    {
        // Arrange
        var toolSet = AgentToolSet.Create([Tool("browse")], ["browse"], MemoryTool, maxToolCalls: 1, progress: null);
        var browse = toolSet.Tools.First(tool => tool.Name == "browse");
        var input = JsonSerializer.SerializeToElement(new { path = "/" });

        // Act
        await browse.Handler(input, CancellationToken.None);
        var second = JsonSerializer.SerializeToElement(await browse.Handler(input, CancellationToken.None));

        // Assert
        Assert.Contains("budget", second.GetProperty("error").GetString());
        Assert.Equal(2, toolSet.Calls.Count);
        Assert.False(toolSet.Calls[0].IsError);
        Assert.True(toolSet.Calls[1].IsError);
    }

    [Fact]
    public async Task WhenTheBudgetIsExhausted_ThenUpdateMemoryStillRuns()
    {
        // Arrange
        var toolSet = AgentToolSet.Create([Tool("browse")], ["browse"], MemoryTool, maxToolCalls: 1, progress: null);
        var browse = toolSet.Tools.First(tool => tool.Name == "browse");
        var memory = toolSet.Tools.First(tool => tool.Name == "update_memory");
        var input = JsonSerializer.SerializeToElement(new { path = "/" });

        // Act
        await browse.Handler(input, CancellationToken.None);
        var memoryResult = JsonSerializer.SerializeToElement(await memory.Handler(input, CancellationToken.None));

        // Assert
        Assert.False(memoryResult.TryGetProperty("error", out _));
        Assert.Equal(2, toolSet.Calls.Count);
        Assert.False(toolSet.Calls[1].IsError);
    }

    [Fact]
    public async Task WhenAToolIsCalled_ThenTheCallIsRecordedAndReported()
    {
        // Arrange
        var reported = new List<AgentTurnUpdate>();
        var toolSet = AgentToolSet.Create([Tool("browse")], ["browse"], MemoryTool, maxToolCalls: 5,
            new SynchronousProgress<AgentTurnUpdate>(reported.Add));

        // Act
        await toolSet.Tools[0].Handler(JsonSerializer.SerializeToElement(new { path = "/Kitchen" }), CancellationToken.None);

        // Assert
        var call = Assert.Single(toolSet.Calls);
        Assert.Equal("browse", call.Name);
        Assert.Contains("/Kitchen", call.Arguments);
        Assert.Contains("browse", call.ResultPreview);
        Assert.IsType<AgentToolCallCompleted>(Assert.Single(reported));
    }

    [Fact]
    public async Task WhenToolArgumentsAreLong_ThenTheRecordedArgumentsAreTruncatedLikeResults()
    {
        // Arrange
        var toolSet = AgentToolSet.Create([Tool("browse")], ["browse"], MemoryTool, maxToolCalls: 5, progress: null);
        var longArguments = JsonSerializer.SerializeToElement(new { path = new string('x', 3000) });

        // Act
        await toolSet.Tools[0].Handler(longArguments, CancellationToken.None);
        toolSet.RecordBackendCall("web_fetch", new string('y', 3000), "ok", isError: false);

        // Assert
        Assert.Equal(2003, toolSet.Calls[0].Arguments.Length);
        Assert.StartsWith("""{"path":"xxx""", toolSet.Calls[0].Arguments);
        Assert.EndsWith("...", toolSet.Calls[0].Arguments);
        Assert.Equal(2003, toolSet.Calls[1].Arguments.Length);
    }

    [Fact]
    public async Task WhenABackendToolCallIsRecorded_ThenItShowsAsACallAndCountsAgainstTheBudget()
    {
        // Arrange
        var updates = new List<AgentTurnUpdate>();
        var toolSet = AgentToolSet.Create([Tool("browse")], ["browse"], MemoryTool, maxToolCalls: 1, new SynchronousProgress<AgentTurnUpdate>(updates.Add));

        // Act
        toolSet.RecordBackendCall("web_search", """{"query":"weather"}""", new string('x', 3000), isError: false);
        var result = await toolSet.Tools[0].Handler(JsonSerializer.SerializeToElement(new { }), CancellationToken.None);

        // Assert
        Assert.Equal(["web_search", "browse"], toolSet.Calls.Select(call => call.Name));
        Assert.Equal("""{"query":"weather"}""", toolSet.Calls[0].Arguments);
        Assert.Equal(2003, toolSet.Calls[0].ResultPreview.Length);
        Assert.True(toolSet.Calls[1].IsError);
        Assert.Contains("budget", JsonSerializer.Serialize(result));
        Assert.Equal(2, updates.Count);
    }

    [Theory]
    [InlineData(7, 17)]
    [InlineData(-5, 10)]
    [InlineData(int.MaxValue, int.MaxValue)]
    public void WhenTheModelRoundLimitIsRead_ThenItIsTheBudgetAtLeastZeroPlusTenWithoutOverflow(int maxToolCalls, int expected)
    {
        // Arrange
        var toolSet = AgentToolSet.Create([], [], MemoryTool, maxToolCalls, progress: null);

        // Act
        var modelRoundLimit = toolSet.ModelRoundLimit;

        // Assert
        Assert.Equal(expected, modelRoundLimit);
    }
}
