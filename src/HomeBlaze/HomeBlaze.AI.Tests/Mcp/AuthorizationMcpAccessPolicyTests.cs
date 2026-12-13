using System.Text.Json;
using HomeBlaze.AI.Mcp;
using HomeBlaze.AI.Tests.Agents;
using HomeBlaze.Authorization;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components.Tests.Access;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Mcp;
using Namotion.Interceptor.Mcp.Abstractions;
using Namotion.Interceptor.Mcp.Tools;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Xunit;

namespace HomeBlaze.AI.Tests.Mcp;

public class AuthorizationMcpAccessPolicyTests
{
    [Theory]
    [InlineData("read", true)]
    [InlineData("READ", true)]
    [InlineData("write", false)]
    [InlineData("execute", false)]
    [InlineData("eXecute", false)]
    [InlineData("history", true)]
    [InlineData("HISTORY", true)]
    [InlineData("no-such-action", false)]
    [InlineData("edit", false)]
    public void WhenAnActionIsAsked_ThenThePermissionsOfThePrincipalAnswer(string action, bool expected)
    {
        // Arrange
        var member = GetStateMember();
        var permissions = new TestUserPermissions { CannotWrite = { member }, CannotInvoke = { member } };
        var accessPolicy = new AuthorizationMcpAccessPolicy(() => permissions);

        // Act
        var isAllowed = accessPolicy.IsAllowed(member, action);

        // Assert
        Assert.Equal(expected, isAllowed);
    }

    [Theory]
    [InlineData("write")]
    [InlineData("execute")]
    public void WhenThePrincipalMayWriteAndRun_ThenWriteAndExecuteAreAllowedIgnoringCase(string action)
    {
        // Arrange
        var member = GetStateMember();
        var accessPolicy = new AuthorizationMcpAccessPolicy(() => new TestUserPermissions());

        // Act
        var isAllowed = accessPolicy.IsAllowed(member, action.ToUpperInvariant());

        // Assert
        Assert.True(isAllowed);
    }

    [Fact]
    public void WhenTheMemberIsNotReadable_ThenItsHistoryIsDenied()
    {
        // Arrange
        var member = GetStateMember();
        var accessPolicy = new AuthorizationMcpAccessPolicy(() => new TestUserPermissions { CannotRead = { member } });

        // Act
        var isAllowed = accessPolicy.IsAllowed(member, AuthorizationActions.History.Name);

        // Assert
        Assert.False(isAllowed);
    }

    [Theory]
    [InlineData("delete")]
    [InlineData("")]
    [InlineData("read ")]
    public void WhenTheActionIsUnknown_ThenItIsDenied(string action)
    {
        // Arrange
        var member = GetStateMember();
        var accessPolicy = TestAccessPolicies.Everything(member.Parent.Subject);

        // Act
        var isAllowed = accessPolicy.IsAllowed(member, action);

        // Assert
        Assert.False(isAllowed);
        Assert.True(accessPolicy.IsAllowed(member, McpAccessActions.Read));
    }

    [Theory]
    [InlineData("read")]
    [InlineData("write")]
    [InlineData("execute")]
    [InlineData("history")]
    [InlineData("delete")]
    public void WhenThePolicyIsDenyAll_ThenEveryActionIsDenied(string action)
    {
        // Arrange
        var accessPolicy = new AuthorizationMcpAccessPolicy(() => FixedPermissions.DenyAll);

        // Act
        var isAllowed = accessPolicy.IsAllowed(GetStateMember(), action);

        // Assert
        Assert.False(isAllowed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenARoleDeniesReadingAnAttributeDeclaredInCSharp_ThenGetPropertyShowsItOnlyWhenAllowed(bool deniesUnit)
    {
        // Arrange
        var context = AgentTestContext.CreateContext();
        var thing = new TestUnitThing(context) { Temperature = 21m, Temperature_Unit = "C" };
        var root = new AgentTestRoot(context) { Children = new Dictionary<string, IInterceptorSubject> { ["Thing"] = thing } };
        var role = new AuthorizationRole
        {
            Name = "no-unit",
            Includes = [BuiltInRoles.OperatorName],
            Deny = deniesUnit ? [new PermissionRule { Paths = ["Thing/Temperature@Unit"], Actions = [PermissionAction.Read] }] : []
        };
        var configuration = new McpServerConfiguration
        {
            PathProvider = new StateAttributePathProvider(),
            AccessPolicy = TestAccessPolicies.Create(role.Name, root, role)
        };
        var getProperty = new McpToolFactory(root, configuration).CreateTools().First(tool => tool.Name == "get_property");

        // Act
        var result = JsonSerializer.SerializeToElement(await getProperty.Handler(
            JsonSerializer.SerializeToElement(new { path = "/Thing/Temperature" }), CancellationToken.None));

        // Assert
        Assert.Equal(!deniesUnit, result.TryGetProperty("attributes", out var attributes) && attributes.TryGetProperty("Unit", out _));
    }

    private static RegisteredSubjectProperty GetStateMember()
    {
        var (room, _) = HomeBlazeMcpToolProviderTests.CreateTestSetup();
        return room.TryGetRegisteredSubject()!.TryGetProperty(nameof(TestThing.Temperature))!;
    }
}
