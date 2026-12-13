using HomeBlaze.Authorization.Tests.Subjects;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Registry.Paths;
using Xunit;

namespace HomeBlaze.Authorization.Tests;

public class SystemRulesTests
{
    [Theory]
    [InlineData(PrincipalKind.Person)]
    [InlineData(PrincipalKind.Anonymous)]
    [InlineData(PrincipalKind.NonHuman)]
    public void WhenAPrincipalWithoutTheFlagHoldsAllowAll_ThenConfigurationWritesAdministrationExecutesAndSubjectWritesAreDenied(PrincipalKind kind)
    {
        // Arrange
        var subject = new TagTestSubject(TestContext.Create()).TryGetRegisteredSubject()!;
        var policy = Compile(kind, TestRoles.AllowAllName, subject.Subject);

        // Act & Assert
        Assert.False(policy.CanWrite(subject.TryGetProperty(nameof(TagTestSubject.Host))!));
        Assert.False(policy.IsAllowed(subject.TryGetProperty("Configure")!, AuthorizationActions.Execute));
        Assert.False(policy.CanWrite(subject.TryGetProperty(nameof(TagTestSubject.Child))!));
        Assert.True(policy.CanWrite(subject.TryGetProperty(nameof(TagTestSubject.Plain))!));
        Assert.True(policy.IsAllowed(subject.TryGetProperty("Start")!, AuthorizationActions.Execute));
    }

    [Fact]
    public void WhenAdministratorRulesAreCompiled_ThenConfigurationWritesAdministrationExecutesAndSubjectWritesAreAllowed()
    {
        // Arrange
        var subject = new TagTestSubject(TestContext.Create()).TryGetRegisteredSubject()!;
        var policy = AuthorizationDefinition.Create(
            [.. BuiltInRoles.All, TestRoles.AllowAll()], SystemRules.ForAdministrator(), AuthorizationActions.All,
            new DefaultPathProvider('/'), subject.Subject, new HomeBlazeMemberTagProvider()).Compile([TestRoles.AllowAllName]);

        // Act & Assert
        Assert.True(policy.CanWrite(subject.TryGetProperty(nameof(TagTestSubject.Host))!));
        Assert.True(policy.IsAllowed(subject.TryGetProperty("Configure")!, AuthorizationActions.Execute));
        Assert.True(policy.CanWrite(subject.TryGetProperty(nameof(TagTestSubject.Child))!));
    }

    [Fact]
    public void WhenAPersonHoldsAllowAll_ThenUserMembersAreNeitherReadNorWritten()
    {
        // Arrange
        var user = new User(TestContext.Create()).TryGetRegisteredSubject()!;
        var policy = Compile(PrincipalKind.Person, TestRoles.AllowAllName, user.Subject);

        // Act & Assert
        foreach (var member in user.Properties)
        {
            Assert.False(policy.CanRead(member), member.Name);
            Assert.False(policy.CanWrite(member), member.Name);
        }
    }

    [Fact]
    public void WhenAPersonHoldsOperator_ThenSecretsAreNeitherReadNorWrittenThroughThePolicy()
    {
        // Arrange
        var subject = new TagTestSubject(TestContext.Create()).TryGetRegisteredSubject()!;
        var policy = Compile(PrincipalKind.Person, BuiltInRoles.OperatorName, subject.Subject);
        var secret = subject.TryGetProperty(nameof(TagTestSubject.Password))!;

        // Act & Assert
        Assert.False(policy.CanRead(secret));
        Assert.False(policy.CanWrite(secret)); // secrets are configuration, which people change only as full administrators
    }

    [Fact]
    public void WhenAnonymousHoldsAllowAll_ThenUsersAreNotReadOrWrittenAndAuthorizationAndRolesNotWrittenOrExecuted()
    {
        // Arrange
        var context = TestContext.Create();
        var user = new User(context).TryGetRegisteredSubject()!;
        var authorization = new Authorization(context).TryGetRegisteredSubject()!;
        var role = new Role(context).TryGetRegisteredSubject()!;
        var policy = Compile(PrincipalKind.Anonymous, TestRoles.AllowAllName, user.Subject);

        // Act & Assert
        foreach (var member in user.Properties)
        {
            Assert.False(policy.CanRead(member), member.Name);
            Assert.False(policy.CanWrite(member), member.Name);
        }

        AssertNotWrittenOrExecuted(policy, authorization);
        AssertNotWrittenOrExecuted(policy, role);
    }

    [Fact]
    public void WhenAPersonHoldsAllowAll_ThenAuthorizationAndRolesAreNotWrittenOrExecuted()
    {
        // Arrange
        var context = TestContext.Create();
        var authorization = new Authorization(context).TryGetRegisteredSubject()!;
        var role = new Role(context).TryGetRegisteredSubject()!;
        var policy = Compile(PrincipalKind.Person, TestRoles.AllowAllName, authorization.Subject);

        // Act & Assert
        AssertNotWrittenOrExecuted(policy, authorization);
        AssertNotWrittenOrExecuted(policy, role);
    }

    [Fact]
    public void WhenAnAgentHoldsAllowAll_ThenEveryActionOnUsersIsDenied()
    {
        // Arrange
        var user = new User(TestContext.Create()).TryGetRegisteredSubject()!;
        var policy = Compile(PrincipalKind.NonHuman, TestRoles.AllowAllName, user.Subject);

        // Act & Assert
        foreach (var member in user.Properties)
        {
            foreach (var action in AuthorizationActions.All)
            {
                Assert.False(policy.IsAllowed(member, action), $"{member.Name} {action.Name}");
            }
        }
    }

    [Fact]
    public void WhenAnAgentHoldsAllowAll_ThenTheEditOperationOfARoleIsDeniedEveryAction()
    {
        // Arrange
        var role = new Role(TestContext.Create()).TryGetRegisteredSubject()!;
        var policy = Compile(PrincipalKind.NonHuman, TestRoles.AllowAllName, role.Subject);
        var edit = role.TryGetProperty("Edit")!;

        // Act & Assert
        foreach (var action in AuthorizationActions.All)
        {
            Assert.False(policy.IsAllowed(edit, action), action.Name);
        }
    }

    private static void AssertNotWrittenOrExecuted(AuthorizationPolicy policy, RegisteredSubject subject)
    {
        foreach (var member in subject.Properties)
        {
            Assert.False(policy.CanWrite(member), member.Name);
            Assert.False(policy.IsAllowed(member, AuthorizationActions.Execute), member.Name);
        }
    }

    // The rules of the built-in roles and the system rules have no paths, so they also apply to subjects outside the root.
    private static AuthorizationPolicy Compile(PrincipalKind kind, string roleName, IInterceptorSubject root) =>
        AuthorizationDefinition.Create(
            [.. BuiltInRoles.All, TestRoles.AllowAll()], SystemRules.For(kind), AuthorizationActions.All,
            new DefaultPathProvider('/'), root, new HomeBlazeMemberTagProvider()).Compile([roleName]);
}
