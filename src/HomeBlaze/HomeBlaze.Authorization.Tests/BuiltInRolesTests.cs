using HomeBlaze.Abstractions;
using HomeBlaze.Authorization.Internal;
using HomeBlaze.Authorization.Tests.Subjects;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Xunit;

namespace HomeBlaze.Authorization.Tests;

public class BuiltInRolesTests
{
    public static TheoryData<string> RoleNames => [BuiltInRoles.ReaderName, BuiltInRoles.OperatorName, BuiltInRoles.AgentName, BuiltInRoles.EverythingName];

    [Theory]
    [MemberData(nameof(RoleNames))]
    public void WhenABuiltInRoleIsCompiledWithTheSystemRules_ThenItCompiles(string roleName)
    {
        // Act
        var policy = Compile(roleName, new TestRoot(TestContext.Create()));

        // Assert
        Assert.NotSame(AuthorizationPolicy.DenyAll, policy);
        Assert.Contains(policy.Roles, role => role.Name == roleName);
    }

    [Theory]
    [InlineData(BuiltInRoles.ReaderName, "Reads every member and its history and executes queries.")]
    [InlineData(BuiltInRoles.OperatorName, "Includes reader, writes every member and executes operations, but not those that rewrite page text.")]
    [InlineData(BuiltInRoles.AgentName, "Includes operator and executes the operations that rewrite page text.")]
    [InlineData(BuiltInRoles.EverythingName, "Allows every action on every member.")]
    [InlineData("custom", null)]
    public void WhenTheDescriptionOfARoleIsAsked_ThenOnlyBuiltInRolesHaveOne(string name, string? expected)
    {
        // Act
        var description = BuiltInRoles.GetDescription(name);

        // Assert
        Assert.Equal(expected, description);
    }

    [Fact]
    public void WhenTheRoleIsReader_ThenItReadsEveryMemberButSecrets()
    {
        // Arrange
        var subject = CreateSubject();
        var policy = Compile(BuiltInRoles.ReaderName, subject.Subject);
        var subjectMetadata = TestMetadata.AddSubjectMetadata(subject);

        // Act & Assert
        Assert.True(policy.CanRead(subject.TryGetProperty(nameof(TagTestSubject.Temperature))!));
        Assert.True(policy.CanRead(subject.TryGetProperty(nameof(TagTestSubject.Child))!));
        Assert.True(policy.CanRead(subject.TryGetProperty(nameof(TagTestSubject.Temperature))!.TryGetAttribute(KnownAttributes.Minimum)!));
        Assert.True(policy.CanRead(subjectMetadata));
        Assert.True(policy.CanRead(subject.TryGetProperty("GetCount")!));
        Assert.True(policy.CanRead(subject.TryGetProperty("Start")!));
        Assert.True(policy.CanRead(subject.TryGetProperty(nameof(TagTestSubject.Host))!));
        Assert.True(policy.CanRead(subject.TryGetProperty(nameof(TagTestSubject.Title))!));
        Assert.True(policy.CanRead(subject.TryGetProperty(nameof(TagTestSubject.Plain))!));
        Assert.False(policy.CanRead(subject.TryGetProperty(nameof(TagTestSubject.Password))!));
    }

    [Fact]
    public void WhenTheRoleIsReader_ThenItReadsHistoryAndExecutesQueries()
    {
        // Arrange
        var subject = CreateSubject();
        var policy = Compile(BuiltInRoles.ReaderName, subject.Subject);

        // Act & Assert
        Assert.True(policy.IsAllowed(subject.TryGetProperty(nameof(TagTestSubject.Temperature))!, AuthorizationActions.History));
        Assert.True(policy.IsAllowed(subject.TryGetProperty(nameof(TagTestSubject.Plain))!, AuthorizationActions.History));
        Assert.True(policy.IsAllowed(subject.TryGetProperty("GetCount")!, AuthorizationActions.Execute));
        Assert.False(policy.IsAllowed(subject.TryGetProperty(nameof(TagTestSubject.Password))!, AuthorizationActions.History));
    }

    [Fact]
    public void WhenTheRoleIsReader_ThenItNeitherWritesNorExecutesOperations()
    {
        // Arrange
        var subject = CreateSubject();
        var policy = Compile(BuiltInRoles.ReaderName, subject.Subject);

        // Act & Assert
        Assert.False(policy.CanWrite(subject.TryGetProperty(nameof(TagTestSubject.Temperature))!));
        Assert.False(policy.CanWrite(subject.TryGetProperty(nameof(TagTestSubject.Plain))!));
        Assert.False(policy.CanWrite(subject.TryGetProperty(nameof(TagTestSubject.Host))!));
        Assert.False(policy.IsAllowed(subject.TryGetProperty("Start")!, AuthorizationActions.Execute));
    }

    [Fact]
    public void WhenTheRoleIsOperator_ThenItExecutesOperationsAndWritesEveryMemberButConfiguration()
    {
        // Arrange
        var subject = CreateSubject();
        var policy = Compile(BuiltInRoles.OperatorName, subject.Subject);
        var subjectMetadata = TestMetadata.AddSubjectMetadata(subject);
        var propertyMetadata = TestMetadata.AddPropertyMetadata(subject, nameof(TagTestSubject.Temperature));

        // Act & Assert
        Assert.True(policy.IsAllowed(subject.TryGetProperty("Start")!, AuthorizationActions.Execute));
        Assert.True(policy.CanWrite(subject.TryGetProperty(nameof(TagTestSubject.Temperature))!));
        Assert.True(policy.CanWrite(subject.TryGetProperty(nameof(TagTestSubject.Plain))!));
        Assert.True(policy.CanWrite(subject.TryGetProperty(nameof(TagTestSubject.Temperature))!.TryGetAttribute(KnownAttributes.Minimum)!));
        Assert.True(policy.CanWrite(subjectMetadata));
        Assert.True(policy.CanWrite(propertyMetadata));
        Assert.True(policy.CanRead(subject.TryGetProperty(nameof(TagTestSubject.Title))!));
        Assert.False(policy.CanWrite(subject.TryGetProperty(nameof(TagTestSubject.Host))!));
    }

    [Fact]
    public void WhenTheRoleIsOperator_ThenTheSystemRulesDenyConfigurationWritesAndConfirmationRequiredOperations()
    {
        // Arrange
        var subject = CreateSubject();
        var policy = Compile(BuiltInRoles.OperatorName, subject.Subject);

        // Act & Assert
        Assert.False(policy.CanWrite(subject.TryGetProperty(nameof(TagTestSubject.Host))!));
        Assert.False(policy.IsAllowed(subject.TryGetProperty("Reset")!, AuthorizationActions.Execute));
    }

    [Fact]
    public void WhenTheRoleIsOperator_ThenItDoesNotExecuteAnOperationThatRewritesPageText()
    {
        // Arrange
        var subject = CreateSubject();
        var policy = Compile(BuiltInRoles.OperatorName, subject.Subject);

        // Act
        var isAllowed = policy.IsAllowed(subject.TryGetProperty("Rewrite")!, AuthorizationActions.Execute);

        // Assert
        Assert.False(isAllowed);
    }

    [Theory]
    [InlineData(BuiltInRoles.AgentName)]
    [InlineData(BuiltInRoles.EverythingName)]
    public void WhenTheRoleIsAgentOrEverything_ThenItExecutesAnOperationThatRewritesPageText(string roleName)
    {
        // Arrange
        var subject = CreateSubject();
        var policy = Compile(roleName, subject.Subject);

        // Act
        var isAllowed = policy.IsAllowed(subject.TryGetProperty("Rewrite")!, AuthorizationActions.Execute);

        // Assert
        Assert.True(isAllowed);
    }

    [Fact]
    public void WhenTheRoleIsAgent_ThenItAllowsWhatOperatorAllows()
    {
        // Arrange
        var subject = CreateSubject();
        var policy = Compile(BuiltInRoles.AgentName, subject.Subject);

        // Act & Assert
        Assert.True(policy.IsAllowed(subject.TryGetProperty("Start")!, AuthorizationActions.Execute));
        Assert.True(policy.CanWrite(subject.TryGetProperty(nameof(TagTestSubject.Temperature))!));
        Assert.False(policy.CanWrite(subject.TryGetProperty(nameof(TagTestSubject.Host))!));
        Assert.False(policy.IsAllowed(subject.TryGetProperty("Reset")!, AuthorizationActions.Execute));
    }

    [Fact]
    public void WhenACustomRoleIncludesOperatorAndAllowsPageText_ThenItExecutesAnOperationThatRewritesPageText()
    {
        // Arrange
        var subject = CreateSubject();
        var pageEditor = new AuthorizationRole
        {
            Name = "page-editor",
            Includes = [BuiltInRoles.OperatorName],
            Allow = [new PermissionRule { Tags = [MemberTags.PageText], Actions = [AuthorizationActions.Execute] }]
        };
        var policy = new RoleCompiler([.. BuiltInRoles.All, pageEditor], RulePathProvider.Instance, subject.Subject)
            .Compile([pageEditor.Name]).Policy;

        // Act
        var isAllowed = policy.IsAllowed(subject.TryGetProperty("Rewrite")!, AuthorizationActions.Execute);

        // Assert
        Assert.True(isAllowed);
    }

    [Fact]
    public void WhenTheRoleIsEverything_ThenItAllowsEveryActionOnAPlainMember()
    {
        // Arrange
        var subject = CreateSubject();
        var policy = Compile(BuiltInRoles.EverythingName, subject.Subject);
        var member = subject.TryGetProperty(nameof(TagTestSubject.Plain))!;

        // Act & Assert
        foreach (var action in AuthorizationActions.All)
        {
            Assert.True(policy.IsAllowed(member, action), action.Name);
        }
    }

    [Fact]
    public void WhenTheRoleIsEverything_ThenTheSystemRulesDenySecretsAndConfigurationWrites()
    {
        // Arrange
        var subject = CreateSubject();
        var policy = Compile(BuiltInRoles.EverythingName, subject.Subject);
        var secret = subject.TryGetProperty(nameof(TagTestSubject.Password))!;
        var configuration = subject.TryGetProperty(nameof(TagTestSubject.Host))!;

        // Act & Assert
        Assert.False(policy.CanRead(secret));
        Assert.False(policy.CanWrite(secret));
        Assert.False(policy.IsAllowed(secret, AuthorizationActions.History));
        Assert.True(policy.CanRead(configuration));
        Assert.False(policy.CanWrite(configuration));
    }

    [Fact]
    public void WhenTheRoleIsEverything_ThenTheSystemRulesDenyEverythingOnAnAgent()
    {
        // Arrange
        var agent = new TestAgent(TestContext.Create()).TryGetRegisteredSubject()!;
        var policy = Compile(BuiltInRoles.EverythingName, agent.Subject);

        // Act & Assert
        AssertDeniesEveryAction(policy, agent);
    }

    [Fact]
    public void WhenAPrincipalIsNoAgent_ThenTheSystemRulesLeaveItToTheRoles()
    {
        // Arrange
        var principal = new TestPrincipal(TestContext.Create()).TryGetRegisteredSubject()!;
        var policy = Compile(BuiltInRoles.EverythingName, principal.Subject);

        // Act
        var canReadStatus = policy.CanRead(principal.TryGetProperty(nameof(TestPrincipal.Status))!);
        var canStop = policy.IsAllowed(principal.TryGetProperty("Stop")!, AuthorizationActions.Execute);

        // Assert
        Assert.True(canReadStatus);
        Assert.True(canStop);
        Assert.True(policy.IsVisible(principal));
    }

    [Fact]
    public void WhenTheRoleIsEverything_ThenTheSystemRulesDenyExecutingAnOperationThatRequiresAUserInterface()
    {
        // Arrange
        var subject = CreateSubject();
        var policy = Compile(BuiltInRoles.EverythingName, subject.Subject);
        var pair = subject.TryGetProperty("Pair")!;
        var start = subject.TryGetProperty("Start")!;

        // Act
        var canPair = policy.IsAllowed(pair, AuthorizationActions.Execute);
        var canStart = policy.IsAllowed(start, AuthorizationActions.Execute);

        // Assert
        Assert.False(canPair);
        Assert.True(canStart);
    }

    [Fact]
    public void WhenTheRoleIsEverything_ThenTheSystemRulesDenyEverythingOnTheAuthorizationAndItsRoles()
    {
        // Arrange
        var context = TestContext.Create();
        var role = new Role(context);
        var authorization = new Authorization(context)
        {
            Roles = new Dictionary<string, Role> { ["myrole"] = role }
        };
        var policy = Compile(BuiltInRoles.EverythingName, authorization);

        // Act & Assert
        AssertDeniesEveryAction(policy, authorization.TryGetRegisteredSubject()!);
        AssertDeniesEveryAction(policy, role.TryGetRegisteredSubject()!);
    }

    private static void AssertDeniesEveryAction(AuthorizationPolicy policy, RegisteredSubject subject)
    {
        Assert.NotEmpty(subject.Properties);
        foreach (var member in subject.Properties)
        {
            foreach (var action in AuthorizationActions.All)
            {
                Assert.False(policy.IsAllowed(member, action), $"{subject.Subject.GetType().Name}.{member.Name}: {action}");
            }
        }

        Assert.False(policy.IsVisible(subject));
    }

    private static RegisteredSubject CreateSubject() =>
        new TagTestSubject(TestContext.Create()).TryGetRegisteredSubject()!;

    private static AuthorizationPolicy Compile(string roleName, IInterceptorSubject root)
    {
        var result = new RoleCompiler(BuiltInRoles.All, RulePathProvider.Instance, root).Compile([roleName]);
        Assert.Null(result.Error);
        return result.Policy;
    }
}
