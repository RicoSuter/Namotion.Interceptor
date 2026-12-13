using HomeBlaze.AI.Agents;
using HomeBlaze.AI.Blazor;
using HomeBlaze.AI.Tests.Agents;
using HomeBlaze.AI.Tests.Mcp;
using HomeBlaze.Authorization;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking;
using Xunit;

namespace HomeBlaze.AI.Tests.Blazor;

public class AgentToolOptionsTests
{
    [Fact]
    public void WhenTheGraphToolsOfOperatorAreListed_ThenEachHasItsSummaryAndTheStateChangingOnesAreMarked()
    {
        // Arrange
        var toolNames = AgentToolNames.Derive(GetPolicy(BuiltInRoles.OperatorName), ["web_search"]);

        // Act
        var options = AgentToolOptions.CreateGraphOptions(toolNames);

        // Assert
        Assert.Equal(
            ["browse", "search", "search_markdown", "get_property", "list_types", "list_methods", "invoke_query", "get_property_history",
             "set_property", "invoke_operation", "edit_markdown", "write_markdown"],
            options.Select(option => option.Name));
        Assert.All(options, option => Assert.NotNull(option.Description));
        Assert.Equal(
            ["set_property", "invoke_operation", "edit_markdown", "write_markdown"],
            options.Where(option => option.CanChangeState).Select(option => option.Name));
        Assert.Equal(["edit_markdown", "write_markdown"], options.Where(option => option.ChangesPages).Select(option => option.Name));
    }

    [Fact]
    public void WhenTheProviderSupportsWebSearch_ThenItIsOfferedAndWebFetchIsNot()
    {
        // Act
        var options = AgentToolOptions.CreateWebOptions([AgentBackendTool.WebSearch]);

        // Assert
        Assert.Equal(["web_search", "web_fetch"], options.Select(option => option.Name));
        Assert.Equal(["Searches the web.", "Not offered by the provider."], options.Select(option => option.Description));
        Assert.Equal([true, false], options.Select(option => option.IsOffered));
        Assert.Equal([true, false], options.Select(option => option.LoadsWebContent));
    }

    [Fact]
    public void WhenNoProviderIsSelected_ThenNoWebToolIsOffered()
    {
        // Act
        var options = AgentToolOptions.CreateWebOptions(null);

        // Assert
        Assert.All(options, option => Assert.False(option.IsOffered));
    }

    [Theory]
    [InlineData(BuiltInRoles.ReaderName, AgentToolOptions.ReadingWarning)]
    [InlineData(BuiltInRoles.OperatorName, AgentToolOptions.ActingWarning)]
    public void WhenAWebToolIsOn_ThenTheWarningFollowsWhetherTheRolesMayAct(string roleName, string expected)
    {
        // Act
        var warning = AgentToolOptions.GetWebWarning(GetPolicy(roleName), ["web_fetch"]);

        // Assert
        Assert.Equal(expected, warning);
    }

    [Fact]
    public void WhenAWebToolIsOnAndTheRolesReadAnOptInTag_ThenTheActingWarningIsShown()
    {
        // Arrange
        var auditor = new AuthorizationRole
        {
            Name = "auditor",
            Includes = [BuiltInRoles.ReaderName],
            Allow = [new PermissionRule { Tags = [MemberTags.AccessControl], Actions = [PermissionAction.Read] }]
        };

        // Act
        var warning = AgentToolOptions.GetWebWarning(GetPolicy(auditor.Name, auditor), ["web_search"]);

        // Assert
        Assert.Equal(AgentToolOptions.ActingWarning, warning);
    }

    [Fact]
    public void WhenNoWebToolIsOn_ThenThereIsNoWarning()
    {
        // Act
        var warning = AgentToolOptions.GetWebWarning(GetPolicy(BuiltInRoles.OperatorName), ["browse"]);

        // Assert
        Assert.Null(warning);
    }

    private static AuthorizationPolicy GetPolicy(string roleName, params AuthorizationRole[] customRoles) =>
        TestAccessPolicies.CreatePolicy(
            roleName, new AgentTestRoot(InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry()), customRoles);
}
