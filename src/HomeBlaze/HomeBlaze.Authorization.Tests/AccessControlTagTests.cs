using HomeBlaze.Authorization.Internal;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Xunit;

namespace HomeBlaze.Authorization.Tests;

public class AccessControlTagTests
{
    [Fact]
    public void WhenAReaderAsksAboutARoleMember_ThenExplainNamesAccessControl()
    {
        // Arrange
        var (authorization, role) = CreateAuthorization();
        var policy = Compile(authorization, BuiltInRoles.ReaderName);

        // Act
        var decision = policy.Explain(role.TryGetProperty(nameof(Role.Allow))!, PermissionAction.Read);

        // Assert
        Assert.False(decision.IsAllowed);
        Assert.Null(decision.AllowedByRule);
        Assert.Equal(MemberTags.AccessControl, decision.UncoveredOptInTag);
    }

    [Fact]
    public void WhenARoleNamesAccessControl_ThenItsAllowRuleCoversTheRoleMembers()
    {
        // Arrange
        var (authorization, role) = CreateAuthorization();
        var auditor = new AuthorizationRole
        {
            Name = "auditor",
            Allow = [new PermissionRule { Tags = [MemberTags.AccessControl], Actions = [PermissionAction.Read] }]
        };
        var policy = Compile(authorization, auditor.Name, auditor);

        // Act
        var decisions = authorization.Properties.Concat(role.Properties)
            .Select(member => policy.Explain(member, PermissionAction.Read))
            .ToList();

        // Assert
        Assert.All(decisions, decision =>
        {
            Assert.Equal(auditor.Allow[0], decision.AllowedByRule);
            Assert.False(decision.IsAllowed);
            Assert.True(decision.IsDeniedBySystem);
        });
    }

    [Fact]
    public void WhenTheRoleAllowsAll_ThenItsAllowRulesCoverEveryActionOnTheRoleMembers()
    {
        // Arrange
        var (authorization, role) = CreateAuthorization();
        var allowAll = TestRoles.AllowAll();
        var policy = Compile(authorization, allowAll.Name, allowAll);

        // Act
        var decisions = authorization.Properties.Concat(role.Properties)
            .SelectMany(member => AuthorizationActions.All.Select(action => policy.Explain(member, action)))
            .ToList();

        // Assert
        Assert.All(decisions, decision =>
        {
            Assert.NotNull(decision.AllowedByRule);
            Assert.False(decision.IsAllowed);
            Assert.True(decision.IsDeniedBySystem);
        });
    }

    private static (RegisteredSubject Authorization, RegisteredSubject Role) CreateAuthorization()
    {
        var context = TestContext.Create();
        var role = new Role(context);
        var authorization = new Authorization(context) { Roles = new Dictionary<string, Role> { ["myrole"] = role } };
        return (authorization.TryGetRegisteredSubject()!, role.TryGetRegisteredSubject()!);
    }

    private static AuthorizationPolicy Compile(RegisteredSubject root, string roleName, params AuthorizationRole[] roles)
    {
        var result = new RoleCompiler([.. BuiltInRoles.All, .. roles], RulePathProvider.Instance, root.Subject).Compile([roleName]);
        Assert.Null(result.Error);
        return result.Policy;
    }
}
