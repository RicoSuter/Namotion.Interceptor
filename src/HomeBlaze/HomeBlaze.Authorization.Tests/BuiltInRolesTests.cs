using HomeBlaze.Abstractions;
using HomeBlaze.AI.Agents;
using HomeBlaze.Authorization.Tests.Subjects;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Registry.Paths;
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
    [InlineData("reader", true)]
    [InlineData("operator", true)]
    [InlineData("agent", true)]
    [InlineData("everything", true)]
    [InlineData("EVERYTHING", false)]
    [InlineData("Reader", false)]
    [InlineData("myrole", false)]
    public void WhenANameIsChecked_ThenOnlyTheExactBuiltInNamesMatch(string name, bool expected)
    {
        // Act
        var isBuiltIn = BuiltInRoles.IsBuiltIn(name);

        // Assert
        Assert.Equal(expected, isBuiltIn);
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

    [Theory]
    [InlineData(PrincipalKind.Person)]
    [InlineData(PrincipalKind.NonHuman)]
    public void WhenTheRoleIsOperator_ThenItDoesNotExecuteAnOperationThatRewritesPageText(PrincipalKind kind)
    {
        // Arrange
        var subject = CreateSubject();
        var policy = Compile(BuiltInRoles.OperatorName, subject.Subject, kind);

        // Act
        var isAllowed = policy.IsAllowed(subject.TryGetProperty("Rewrite")!, AuthorizationActions.Execute);

        // Assert
        Assert.False(isAllowed);
    }

    [Theory]
    [InlineData(BuiltInRoles.AgentName, PrincipalKind.NonHuman)]
    [InlineData(BuiltInRoles.EverythingName, PrincipalKind.NonHuman)]
    [InlineData(BuiltInRoles.EverythingName, PrincipalKind.Person)]
    public void WhenTheRoleIsAgentOrEverything_ThenItExecutesAnOperationThatRewritesPageText(string roleName, PrincipalKind kind)
    {
        // Arrange
        var subject = CreateSubject();
        var policy = Compile(roleName, subject.Subject, kind);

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

    [Theory]
    [InlineData(PrincipalKind.Person)]
    [InlineData(PrincipalKind.NonHuman)]
    public void WhenACustomRoleIncludesOperatorAndAllowsPageText_ThenItExecutesAnOperationThatRewritesPageText(PrincipalKind kind)
    {
        // Arrange
        var subject = CreateSubject();
        var pageEditor = new AuthorizationRole
        {
            Name = "page-editor",
            Includes = [BuiltInRoles.OperatorName],
            Allow = [new PermissionRule { Tags = [MemberTags.PageText], Actions = [AuthorizationActions.Execute] }]
        };
        var policy = Compile(pageEditor.Name, subject.Subject, kind, pageEditor);

        // Act
        var isAllowed = policy.IsAllowed(subject.TryGetProperty("Rewrite")!, AuthorizationActions.Execute);

        // Assert
        Assert.True(isAllowed);
    }

    [Fact]
    public void WhenTheRoleIsEverything_ThenItAllowsEveryActionButAdministerOnAPlainMember()
    {
        // Arrange
        var subject = CreateSubject();
        var policy = Compile(BuiltInRoles.EverythingName, subject.Subject);
        var member = subject.TryGetProperty(nameof(TagTestSubject.Plain))!;

        // Act & Assert
        foreach (var action in AuthorizationActions.All)
        {
            // The system rules of agents, which these tests compile with, deny administering.
            Assert.Equal(action != AuthorizationActions.Administer, policy.IsAllowed(member, action));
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
        // The agent keeps the services it is given until a turn runs, so an agent that never starts needs none of them.
        var subject = new LlmAgent(new AgentServices(null!, new AgentTurnTokenRegistry(), null!, TimeProvider.System, null!), NullLogger<LlmAgent>.Instance);
        ((IInterceptorSubject)subject).Context.AddFallbackContext(TestContext.Create());
        var agent = subject.TryGetRegisteredSubject()!;
        var policy = Compile(BuiltInRoles.EverythingName, agent.Subject);

        // Act & Assert
        AssertDeniesEveryAction(policy, agent);
    }

    [Fact]
    public void WhenTheRoleIsEverything_ThenTheSystemRulesDenyEverythingOnTheAuthorizationAndItsRoles()
    {
        // Arrange
        var context = TestContext.Create();
        var authorization = new Authorization(context);
        authorization.ReplaceRoles([new AuthorizationRole { Name = "myrole" }]);
        var role = authorization.Roles["myrole"];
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

    private static AuthorizationPolicy Compile(
        string roleName, IInterceptorSubject root, PrincipalKind kind = PrincipalKind.NonHuman, params AuthorizationRole[] customRoles) =>
        AuthorizationDefinition.Create(
            [.. BuiltInRoles.All, .. customRoles],
            SystemRules.For(kind),
            AuthorizationActions.All,
            new DefaultPathProvider('/'),
            root,
            new HomeBlazeMemberTagProvider()).Compile([roleName]);
}
