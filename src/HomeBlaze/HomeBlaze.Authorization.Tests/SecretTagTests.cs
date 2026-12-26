using HomeBlaze.Authorization.Internal;
using HomeBlaze.Authorization.Tests.Subjects;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Xunit;

namespace HomeBlaze.Authorization.Tests;

public class SecretTagTests
{
    [Fact]
    public void WhenAnAllowRuleWithoutTagsAsksAboutASecret_ThenItDoesNotCoverItAndExplainNamesSecret()
    {
        // Arrange
        var subject = CreateSubject();
        var writer = new AuthorizationRole
        {
            Name = "writer",
            Allow = [new PermissionRule { Actions = [PermissionAction.Read, PermissionAction.Write] }]
        };
        var policy = Compile(subject, writer.Name, writer);

        // Act
        var secretWrite = policy.Explain(subject.TryGetProperty(nameof(TagTestSubject.Password))!, PermissionAction.Write);
        var plainWrite = policy.Explain(subject.TryGetProperty(nameof(TagTestSubject.Plain))!, PermissionAction.Write);

        // Assert
        Assert.False(secretWrite.IsAllowed);
        Assert.Null(secretWrite.AllowedByRule);
        Assert.Equal(MemberTags.Secret, secretWrite.UncoveredOptInTag);
        Assert.True(plainWrite.IsAllowed);
    }

    [Fact]
    public void WhenAnAllowRuleNamesOnlyConfigurationAndAsksAboutASecretConfiguration_ThenItDoesNotCoverItAndExplainNamesSecret()
    {
        // Arrange
        var subject = CreateSubject();
        var configurationWriter = new AuthorizationRole
        {
            Name = "configuration-writer",
            Allow = [new PermissionRule { Tags = [MemberTags.Configuration], Actions = [PermissionAction.Read, PermissionAction.Write] }]
        };
        var policy = Compile(subject, configurationWriter.Name, configurationWriter);
        var secret = subject.TryGetProperty(nameof(TagTestSubject.Password))!;

        // Act
        var decisions = new[] { PermissionAction.Read, PermissionAction.Write }
            .Select(action => policy.Explain(secret, action))
            .ToList();

        // Assert
        Assert.All(decisions, decision =>
        {
            Assert.False(decision.IsAllowed);
            Assert.Null(decision.AllowedByRule);
            Assert.Equal(MemberTags.Secret, decision.UncoveredOptInTag);
        });
    }

    [Fact]
    public void WhenARuleNamesSecret_ThenItsAllowRuleCoversTheSecretAndTheSystemRulesStillDeny()
    {
        // Arrange
        var subject = CreateSubject();
        var secretWriter = new AuthorizationRole
        {
            Name = "secret-writer",
            Allow = [new PermissionRule { Tags = [MemberTags.Secret], Actions = [PermissionAction.Read, PermissionAction.Write] }]
        };
        var policy = Compile(subject, secretWriter.Name, secretWriter);
        var secret = subject.TryGetProperty(nameof(TagTestSubject.Password))!;

        // Act
        var decisions = new[] { PermissionAction.Read, PermissionAction.Write }
            .Select(action => policy.Explain(secret, action))
            .ToList();

        // Assert
        Assert.All(decisions, decision =>
        {
            Assert.Equal(secretWriter.Allow[0], decision.AllowedByRule);
            Assert.Null(decision.UncoveredOptInTag);
            Assert.False(decision.IsAllowed);
            Assert.True(decision.IsDeniedBySystem);
        });
    }

    private static RegisteredSubject CreateSubject() =>
        new TagTestSubject(TestContext.Create()).TryGetRegisteredSubject()!;

    private static AuthorizationPolicy Compile(RegisteredSubject root, string roleName, params AuthorizationRole[] roles)
    {
        var result = new RoleCompiler([.. BuiltInRoles.All, .. roles], RulePathProvider.Instance, root.Subject).Compile([roleName], PrincipalKind.Person);
        Assert.Null(result.Error);
        return result.Policy;
    }
}
