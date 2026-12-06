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
            Includes = [BuiltInRoles.EverythingName],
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
        Assert.False(permissions.IsVisible(registered));
        Assert.False(permissions.CanRead(title));
        Assert.False(permissions.CanReadHistory(title));
        Assert.False(permissions.CanEdit(title));
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    public void WhenAPageIsEdited_ThenOnlyTheCallerOfAnOperationMayAsThePrincipalMay(bool forOperation, bool principalCannotEdit, bool expected)
    {
        // Arrange
        var (thing, root) = CreateThing();
        var member = thing.TryGetRegisteredSubject()!.TryGetProperty(nameof(TestThing.Temperature))!;
        var principal = new TestUserPermissions();
        if (principalCannotEdit)
        {
            principal.CannotEdit.Add(member);
        }

        var configuration = new McpServerConfiguration
        {
            PathProvider = new StateAttributePathProvider(),
            AccessPolicy = new AuthorizationMcpAccessPolicy(() => principal)
        };
        var permissions = McpPageReadAccess.Create(configuration).CreatePermissions(root, forOperation);

        // Act
        var canEdit = permissions.CanEdit(member);

        // Assert
        Assert.Equal(expected, canEdit);
        Assert.False(permissions.CanWrite(member));
        Assert.False(permissions.CanInvoke(member));
        Assert.False(permissions.CanAdminister(member));
    }

    [Fact]
    public void WhenTheAccessPolicyIsNotThatOfAPrincipal_ThenNoPageIsEditedAndNoHistoryIsRead()
    {
        // Arrange
        var (thing, root) = CreateThing();
        var member = thing.TryGetRegisteredSubject()!.TryGetProperty(nameof(TestThing.Temperature))!;
        var configuration = new McpServerConfiguration
        {
            PathProvider = new StateAttributePathProvider(),
            AccessPolicy = AllowAllMcpAccessPolicy.Instance
        };
        var permissions = McpPageReadAccess.Create(configuration).CreatePermissions(root, forOperation: true);

        // Act
        var canRead = permissions.CanRead(member);
        var canEdit = permissions.CanEdit(member);
        var canReadHistory = permissions.CanReadHistory(member);

        // Assert
        Assert.True(canRead);
        Assert.False(canEdit);
        Assert.False(canReadHistory);
    }

    private static (TestThing Thing, AgentTestRoot Root) CreateThing()
    {
        var thing = new TestThing { Name = "Pump", Temperature = 21 };
        var root = new AgentTestRoot(AgentTestContext.CreateContext()) { Children = new Dictionary<string, IInterceptorSubject> { ["Thing"] = thing } };
        return (thing, root);
    }
}
