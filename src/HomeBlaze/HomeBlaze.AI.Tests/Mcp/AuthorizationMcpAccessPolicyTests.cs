using System.Text.Json;
using HomeBlaze.AI.Mcp;
using HomeBlaze.AI.Tests.Agents;
using HomeBlaze.Authorization;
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
    public static TheoryData<string, string> ActionNames => new()
    {
        { "read", "read" },
        { "write", "write" },
        { "execute", "execute" },
        { "history", "history" },
        { "READ", "read" },
        { "Write", "write" },
        { "eXecute", "execute" },
        { "HISTORY", "history" }
    };

    [Theory]
    [MemberData(nameof(ActionNames))]
    public void WhenARoleAllowsOnlyOneAction_ThenOnlyThatActionIsAllowedIgnoringCase(string action, string allowedAction)
    {
        // Arrange
        var role = new AuthorizationRole
        {
            Name = "OnlyOne",
            Allow = [new PermissionRule { Paths = ["**"], Actions = [new PermissionAction(allowedAction)] }]
        };
        var member = GetStateMember();
        var accessPolicy = TestAccessPolicies.Create(role.Name, member.Parent.Subject, role);

        // Act
        var isAllowed = accessPolicy.IsAllowed(member, action);
        var otherActions = AuthorizationActions.All
            .Where(other => !other.Name.Equals(allowedAction, StringComparison.OrdinalIgnoreCase))
            .Select(other => accessPolicy.IsAllowed(member, other.Name));

        // Assert
        Assert.True(isAllowed);
        Assert.All(otherActions, Assert.False);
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
        var accessPolicy = new AuthorizationMcpAccessPolicy(() => AuthorizationPolicy.DenyAll);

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
            Name = "NoUnit",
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
        var (room, _) = HomeBlazeMcpToolProviderTests.CreateTestSetup(isReadOnly: false);
        return room.TryGetRegisteredSubject()!.TryGetProperty(nameof(TestThing.Temperature))!;
    }
}
