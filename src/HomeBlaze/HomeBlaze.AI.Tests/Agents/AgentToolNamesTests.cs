using HomeBlaze.AI.Agents;
using HomeBlaze.AI.Mcp;
using HomeBlaze.AI.Tests.Mcp;
using HomeBlaze.Authorization;
using HomeBlaze.Storage.Files;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking;
using Xunit;

namespace HomeBlaze.AI.Tests.Agents;

public class AgentToolNamesTests
{
    // The policy of the role over an empty graph, with the custom roles.
    private static AuthorizationPolicy GetPolicy(string roleName, params AuthorizationRole[] customRoles) =>
        TestAccessPolicies.CreatePolicy(
            roleName, new AgentTestRoot(InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry()), customRoles);

    [Theory]
    [InlineData("browse", false)]
    [InlineData("invoke_query", false)]
    [InlineData("invoke_operation", true)]
    [InlineData("set_property", true)]
    [InlineData("edit_markdown", true)]
    [InlineData("write_markdown", true)]
    public void WhenCheckingATool_ThenOnlyTheWriteToolsChangeState(string toolName, bool expected)
    {
        // Act
        var changesState = AgentToolNames.StateChangingTools.Contains(toolName);

        // Assert
        Assert.Equal(expected, changesState);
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
}
