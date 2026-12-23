using HomeBlaze.Abstractions;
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
            Assert.True(decision.IsAllowed);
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
            .SelectMany(member => AuthorizationActions.All.Select(action => (Action: action, Decision: policy.Explain(member, action))))
            .ToList();

        // Assert
        // The system rules deny a person without the administrator setting every action on them but read.
        Assert.All(decisions, item =>
        {
            Assert.NotNull(item.Decision.AllowedByRule);
            Assert.Equal(item.Action == PermissionAction.Read, item.Decision.IsAllowed);
            Assert.Equal(item.Action != PermissionAction.Read, item.Decision.IsDeniedBySystem);
        });
    }

    [Fact]
    public void WhenAnyRegisteredMemberOfUserIsTagged_ThenItCarriesAccessControl()
    {
        // Arrange
        var user = new User(TestContext.Create()).TryGetRegisteredSubject()!;
        TestMetadata.AddPropertyMetadata(user, nameof(User.Email));
        TestMetadata.AddSubjectMetadata(user);
        var provider = new HomeBlazeMemberTagProvider();

        // Act
        var untagged = user.Properties
            .Where(member => !provider.GetTags(member).Contains(MemberTags.AccessControl))
            .Select(member => member.Name)
            .ToList();

        // Assert
        Assert.Empty(untagged);
        var names = user.Properties.Select(member => member.Name).ToList();
        Assert.Contains(nameof(User.IsAdministrator), names);
        Assert.Contains(nameof(User.Roles), names);
        Assert.Contains(nameof(User.RemoveDisabledReason), names);
        Assert.Contains("Lock", names);
        Assert.Contains(user.Properties, member => member.IsAttribute);
        Assert.Contains(KnownAttributes.Metadata, names);
        Assert.Contains(MemberTags.AccessControl, HomeBlazeMemberTagProvider.GetMetadataTags(user, isAttribute: false));
        Assert.Contains(MemberTags.AccessControl, HomeBlazeMemberTagProvider.GetMetadataTags(user, isAttribute: true));
    }

    private static (RegisteredSubject Authorization, RegisteredSubject Role) CreateAuthorization()
    {
        var context = TestContext.Create();
        var authorization = new Authorization(context);
        authorization.ReplaceRoles([new AuthorizationRole { Name = "myrole" }]);
        return (authorization.TryGetRegisteredSubject()!, authorization.Roles["myrole"].TryGetRegisteredSubject()!);
    }

    // As a person, whose system rules do not deny reading the Authorization subject and its roles.
    private static AuthorizationPolicy Compile(RegisteredSubject root, string roleName, params AuthorizationRole[] roles)
    {
        var result = new RoleCompiler([.. BuiltInRoles.All, .. roles], RulePathProvider.Instance, root.Subject).Compile([roleName], PrincipalKind.Person);
        Assert.Null(result.Error);
        return result.Policy;
    }
}
