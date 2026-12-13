using HomeBlaze.Abstractions;
using HomeBlaze.Authorization.Internal;
using HomeBlaze.Authorization.Tests.Subjects;
using HomeBlaze.Services.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Xunit;

namespace HomeBlaze.Authorization.Tests;

public class BuiltInRolesTests
{
    public static TheoryData<string> RoleNames => [BuiltInRoles.ReaderName, BuiltInRoles.OperatorName];

    [Theory]
    [MemberData(nameof(RoleNames))]
    public void WhenABuiltInRoleIsCompiledWithTheSystemRules_ThenItCompiles(string roleName)
    {
        // Act
        var policy = Compile(roleName, new TestRoot(TestContext.Create()));

        // Assert
        Assert.NotSame(AuthorizationPolicy.DenyAll, policy);
    }

    [Theory]
    [InlineData(BuiltInRoles.ReaderName, "Reads every member and its history and executes queries, except members with an opt-in tag.")]
    [InlineData(BuiltInRoles.OperatorName, "Includes reader, writes every member and executes operations, except members with an opt-in tag.")]
    [InlineData("custom", null)]
    public void WhenTheDescriptionOfARoleIsAsked_ThenOnlyBuiltInRolesHaveOne(string name, string? expected)
    {
        // Act
        var description = BuiltInRoles.GetDescription(name);

        // Assert
        Assert.Equal(expected, description);
    }

    [Theory]
    [InlineData("reader", true)]
    [InlineData("operator", true)]
    [InlineData("OPERATOR", false)]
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
    public void WhenTheBuiltInRolesAreListed_ThenTheyAreReaderAndOperator()
    {
        // Act
        var names = BuiltInRoles.All.Select(role => role.Name);

        // Assert
        Assert.Equal(["reader", "operator"], names);
        Assert.False(BuiltInRoles.IsBuiltIn("everything"));
        Assert.False(BuiltInRoles.IsBuiltIn("agent"));
    }

    [Fact]
    public void WhenTheActionsAreListed_ThenTheyAreReadWriteExecuteAndHistory()
    {
        // Act
        var names = AuthorizationActions.All.Select(action => action.Name);

        // Assert
        Assert.Equal(["read", "write", "execute", "history"], names);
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

    [Theory]
    [InlineData(BuiltInRoles.ReaderName, false)]
    [InlineData(BuiltInRoles.OperatorName, false)]
    [InlineData(TestRoles.AllowAllName, true)]
    public void WhenARoleIsAskedToExecuteAnUnfilteredQuery_ThenOnlyAllowAllAllowsIt(string roleName, bool expected)
    {
        // Arrange
        var subject = CreateSubject();
        var policy = Compile(roleName, subject.Subject);

        // Act
        var canExecute = policy.IsAllowed(subject.TryGetProperty("GetEntries")!, AuthorizationActions.Execute);
        var canRead = policy.CanRead(subject.TryGetProperty("GetEntries")!);

        // Assert
        Assert.Equal(expected, canExecute);
        Assert.Equal(expected, canRead);
    }

    [Theory]
    [InlineData(BuiltInRoles.ReaderName, false)]
    [InlineData(TestRoles.AllowAllName, true)]
    public void WhenARoleIsAskedToRunTheRecentLogsAndEventsQueries_ThenTheyAreTaggedUnfilteredAndOnlyAllowAllRunsThem(string roleName, bool expected)
    {
        // Arrange
        var hostSystem = new HostSystem(NullLogger<HostSystem>.Instance);
        ((IInterceptorSubject)hostSystem).Context.AddFallbackContext(TestContext.Create());
        var policy = Compile(roleName, hostSystem);
        var queries = new[]
        {
            hostSystem.Logs.TryGetRegisteredSubject()!.TryGetProperty(nameof(HostLogs.GetRecentLogs))!,
            hostSystem.Events.TryGetRegisteredSubject()!.TryGetProperty(nameof(HostEvents.GetRecentEvents))!
        };

        // Act & Assert
        foreach (var query in queries)
        {
            Assert.Contains(MemberTags.Unfiltered, new HomeBlazeMemberTagProvider().GetTags(query));
            Assert.Equal(expected, policy.IsAllowed(query, AuthorizationActions.Execute));
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void WhenACustomRoleAllowsExecutingAnUnfilteredQueryByItsPath_ThenItExecutesItOnlyWhenItNamesTheUnfilteredTag(bool namesTheTag, bool expected)
    {
        // Arrange
        var subject = CreateSubject();
        var logReader = new AuthorizationRole
        {
            Name = "log-reader",
            Includes = [BuiltInRoles.ReaderName],
            Allow = [new PermissionRule
            {
                Paths = ["**/GetEntries"],
                Tags = namesTheTag ? [MemberTags.Unfiltered] : [],
                Actions = [AuthorizationActions.Execute]
            }]
        };
        var compiler = new RoleCompiler([.. BuiltInRoles.All, logReader], RulePathProvider.Instance, subject.Subject);
        var query = subject.TryGetProperty("GetEntries")!;

        // Act
        var logReaderCanExecute = compiler.Compile([logReader.Name], PrincipalKind.NonHuman).Policy.IsAllowed(query, AuthorizationActions.Execute);
        var readerCanExecute = compiler.Compile([BuiltInRoles.ReaderName], PrincipalKind.NonHuman).Policy.IsAllowed(query, AuthorizationActions.Execute);

        // Assert
        Assert.Equal(expected, logReaderCanExecute);
        Assert.False(readerCanExecute);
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
    public void WhenTheRoleAllowsAll_ThenTheSystemRulesDenySecretsAndConfigurationWrites()
    {
        // Arrange
        var subject = CreateSubject();
        var policy = Compile(TestRoles.AllowAllName, subject.Subject);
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
    public void WhenTheRoleAllowsAll_ThenTheSystemRulesDenyEverythingOnAnAgent()
    {
        // Arrange
        var agent = new TestAgent(TestContext.Create()).TryGetRegisteredSubject()!;
        var policy = Compile(TestRoles.AllowAllName, agent.Subject);

        // Act & Assert
        AssertDeniesEveryAction(policy, agent);
    }

    [Fact]
    public void WhenAPrincipalIsNoAgent_ThenTheSystemRulesLeaveItToTheRoles()
    {
        // Arrange
        var principal = new TestPrincipal(TestContext.Create()).TryGetRegisteredSubject()!;
        var policy = Compile(TestRoles.AllowAllName, principal.Subject);

        // Act
        var canReadStatus = policy.CanRead(principal.TryGetProperty(nameof(TestPrincipal.Status))!);
        var canStop = policy.IsAllowed(principal.TryGetProperty("Stop")!, AuthorizationActions.Execute);

        // Assert
        Assert.True(canReadStatus);
        Assert.True(canStop);
        Assert.True(policy.IsReadable(principal));
    }

    [Theory]
    [InlineData(PrincipalKind.NonHuman, false)]
    [InlineData(PrincipalKind.Person, true)]
    public void WhenTheRoleAllowsAll_ThenOnlyAPersonExecutesAnOperationThatRequiresAUserInterface(PrincipalKind kind, bool expected)
    {
        // Arrange
        var subject = CreateSubject();
        var policy = Compile(TestRoles.AllowAllName, subject.Subject, kind);
        var pair = subject.TryGetProperty("Pair")!;
        var start = subject.TryGetProperty("Start")!;

        // Act
        var canPair = policy.IsAllowed(pair, AuthorizationActions.Execute);
        var canStart = policy.IsAllowed(start, AuthorizationActions.Execute);

        // Assert
        Assert.Equal(expected, canPair);
        Assert.True(canStart);
    }

    [Fact]
    public void WhenTheRoleAllowsAll_ThenTheSystemRulesLeaveAnAgentOnlyReadOnTheAuthorizationAndItsRoles()
    {
        // Arrange
        var context = TestContext.Create();
        var authorization = new Authorization(context);
        authorization.ReplaceRoles([new AuthorizationRole { Name = "myrole" }]);
        var role = authorization.Roles["myrole"];
        var policy = Compile(TestRoles.AllowAllName, authorization);

        // Act
        var members = authorization.TryGetRegisteredSubject()!.Properties.Concat(role.TryGetRegisteredSubject()!.Properties).ToList();

        // Assert
        Assert.NotEmpty(members);
        foreach (var member in members)
        {
            Assert.True(policy.IsAllowed(member, PermissionAction.Read), member.Name);
            Assert.False(policy.IsAllowed(member, PermissionAction.Write), member.Name);
            Assert.False(policy.IsAllowed(member, AuthorizationActions.Execute), member.Name);
            Assert.False(policy.IsAllowed(member, AuthorizationActions.History), member.Name);
        }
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

        Assert.False(policy.IsReadable(subject));
    }

    private static RegisteredSubject CreateSubject() =>
        new TagTestSubject(TestContext.Create()).TryGetRegisteredSubject()!;

    private static AuthorizationPolicy Compile(string roleName, IInterceptorSubject root, PrincipalKind kind = PrincipalKind.NonHuman)
    {
        var result = new RoleCompiler([.. BuiltInRoles.All, TestRoles.AllowAll()], RulePathProvider.Instance, root).Compile([roleName], kind);
        Assert.Null(result.Error);
        return result.Policy;
    }
}
