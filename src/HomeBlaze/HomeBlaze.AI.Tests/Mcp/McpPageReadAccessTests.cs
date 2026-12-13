using HomeBlaze.AI.Mcp;
using HomeBlaze.AI.Tests.Agents;
using HomeBlaze.Authorization;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components.Tests.Access;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Mcp;
using Namotion.Interceptor.Registry;
using Xunit;
using HomeBlaze.Authorization.Tests;

namespace HomeBlaze.AI.Tests.Mcp;

/// <summary>The permissions that a query or an operation called through the tools reads with.</summary>
public class McpPageReadAccessTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhenTheToolsHideASubject_ThenNoneOfItsMembersIsReadable(bool forOperation)
    {
        // Arrange: every member the tools list is denied, so the tools hide the thing, while its derived title is not denied
        var thing = new TestThing { Name = "Pump" };
        var root = new AgentTestRoot(AgentTestContext.CreateContext()) { Children = new Dictionary<string, IInterceptorSubject> { ["Thing"] = thing } };
        var role = new AuthorizationRole
        {
            Name = "no-thing-state",
            Allow = TestRoles.AllowAll().Allow,
            Deny =
            [
                new PermissionRule
                {
                    Paths =
                    [
                        "Thing/" + nameof(TestThing.Name),
                        "Thing/" + nameof(TestThing.Temperature),
                        "Thing/" + nameof(TestThing.TargetTemperature),
                        "Thing/" + nameof(TestThing.Child)
                    ],
                    Actions = [PermissionAction.Read]
                }
            ]
        };
        var configuration = new McpServerConfiguration
        {
            PathProvider = new StateAttributePathProvider(),
            AccessPolicy = TestAccessPolicies.Create(role.Name, root, role)
        };
        var permissions = McpPageReadAccess.Create(configuration).CreatePermissions(root, forOperation);
        var registered = thing.TryGetRegisteredSubject()!;
        var title = registered.TryGetProperty(nameof(TestThing.Title))!;

        // Act & Assert
        Assert.False(permissions.CanRead(registered));
        Assert.False(permissions.CanRead(title));
        Assert.False(permissions.CanReadHistory(title));
        Assert.False(permissions.CanInvoke(title));
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    public void WhenAMethodIsAskedToRun_ThenOnlyTheCallerOfAnOperationMayAsThePrincipalMay(bool forOperation, bool principalCannotInvoke, bool expected)
    {
        // Arrange
        var (thing, root) = CreateThing();
        var member = thing.TryGetRegisteredSubject()!.TryGetProperty(nameof(TestThing.Temperature))!;
        var principal = new TestUserPermissions();
        if (principalCannotInvoke)
        {
            principal.CannotInvoke.Add(member);
        }

        var configuration = new McpServerConfiguration
        {
            PathProvider = new StateAttributePathProvider(),
            AccessPolicy = new AuthorizationMcpAccessPolicy(() => principal)
        };
        var permissions = McpPageReadAccess.Create(configuration).CreatePermissions(root, forOperation, operation: member);

        // Act
        var canInvoke = permissions.CanInvoke(member);

        // Assert
        Assert.Equal(expected, canInvoke);
        Assert.False(permissions.CanWrite(member));
        Assert.False(permissions.CanAdminister(member));
    }

    [Fact]
    public void WhenAnOperationAsksToRunAnotherMethodOfItsSubject_ThenItIsRefused()
    {
        // Arrange
        var (thing, root) = CreateThing();
        var registered = thing.TryGetRegisteredSubject()!;
        var operation = registered.TryGetProperty(nameof(TestThing.Temperature))!;
        var otherMember = registered.TryGetProperty(nameof(TestThing.TargetTemperature))!;
        var configuration = new McpServerConfiguration
        {
            PathProvider = new StateAttributePathProvider(),
            AccessPolicy = new AuthorizationMcpAccessPolicy(() => new TestUserPermissions())
        };
        var permissions = McpPageReadAccess.Create(configuration).CreatePermissions(root, forOperation: true, operation);

        // Act
        var canInvokeOperation = permissions.CanInvoke(operation);
        var canInvokeOtherMember = permissions.CanInvoke(otherMember);

        // Assert
        Assert.True(canInvokeOperation);
        Assert.False(canInvokeOtherMember);
    }

    [Fact]
    public void WhenTheAccessPolicyIsNotThatOfAPrincipal_ThenNothingRunsAndNoHistoryIsRead()
    {
        // Arrange
        var (thing, root) = CreateThing();
        var member = thing.TryGetRegisteredSubject()!.TryGetProperty(nameof(TestThing.Temperature))!;
        var configuration = new McpServerConfiguration
        {
            PathProvider = new StateAttributePathProvider(),
            AccessPolicy = AllowAllMcpAccessPolicy.Instance
        };
        var permissions = McpPageReadAccess.Create(configuration).CreatePermissions(root, forOperation: true, operation: member);

        // Act
        var canRead = permissions.CanRead(member);
        var canInvoke = permissions.CanInvoke(member);
        var canReadHistory = permissions.CanReadHistory(member);

        // Assert
        Assert.True(canRead);
        Assert.False(canInvoke);
        Assert.False(canReadHistory);
    }

    private static (TestThing Thing, AgentTestRoot Root) CreateThing()
    {
        var thing = new TestThing { Name = "Pump", Temperature = 21 };
        var root = new AgentTestRoot(AgentTestContext.CreateContext()) { Children = new Dictionary<string, IInterceptorSubject> { ["Thing"] = thing } };
        return (thing, root);
    }
}
