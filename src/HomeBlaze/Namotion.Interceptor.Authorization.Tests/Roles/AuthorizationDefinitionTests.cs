using System.Collections.Immutable;
using Namotion.Interceptor.Authorization.Tests.Models;
using static Namotion.Interceptor.Authorization.Tests.Policies;
using static Namotion.Interceptor.Authorization.Tests.TestGraph;

namespace Namotion.Interceptor.Authorization.Tests.Roles;

public class AuthorizationDefinitionTests
{
    [Fact]
    public void WhenOneRoleHasAnInvalidRule_ThenCreateSucceedsAndPrincipalsNotReachingItAreUnaffected()
    {
        // Arrange
        var home = Create();
        AuthorizationRole[] roles = [Role("Reader", allow: [Rule(Read, tags: ["state"])]), Role("Broken", allow: [Rule([], tags: ["state"])])];

        // Act
        var definition = Define(roles);
        var reader = definition.Compile(["Reader"]);

        // Assert
        Assert.True(reader.CanRead(Member(home.Wifi!, nameof(Wifi.Ssid))));
        Assert.False(reader.CanWrite(Member(home.Wifi!, nameof(Wifi.Ssid))));
    }

    [Fact]
    public void WhenAPrincipalHoldsARoleWithAnInvalidRule_ThenCompileThrowsItsError()
    {
        // Arrange
        var definition = Define([Role("Reader", allow: [Rule(Read)]), Role("Broken", allow: [Rule([], tags: ["state"])])]);

        // Act & Assert
        var exception = Assert.Throws<AuthorizationException>(() => definition.Compile(["Reader", "Broken"]));
        Assert.Equal("A rule of role 'Broken' has no actions.", exception.Message);
    }

    [Fact]
    public void WhenAPrincipalIncludesARoleWithAnInvalidRuleTransitively_ThenCompileThrowsItsError()
    {
        // Arrange
        var definition = Define(
        [
            Role("Top", includes: ["Middle"]),
            Role("Middle", includes: ["Broken"]),
            Role("Broken", deny: [Rule(Read, paths: ["Rooms[Kitchen]"])]),
            Role("Reader", allow: [Rule(Read)])
        ]);

        // Act & Assert
        var exception = Assert.Throws<AuthorizationException>(() => definition.Compile(["Top"]));
        Assert.StartsWith("Path pattern 'Rooms[Kitchen]' of role 'Broken' matches no member", exception.Message);
        Assert.True(definition.Compile(["Reader"]).CanRead(Member(Create().Wifi!, nameof(Wifi.Ssid))));
    }

    [Fact]
    public void WhenSeveralRolesOfAPrincipalAreBroken_ThenCompileThrowsTheErrorOfTheFirstInClosureOrder()
    {
        // Arrange
        var definition = Define(
        [
            Role("Agent", allow: [Rule([new PermissionAction("histroy")])], includes: ["Base"]),
            Role("Base", allow: [Rule([], tags: ["state"])])
        ]);

        // Act & Assert
        var exception = Assert.Throws<AuthorizationException>(() => definition.Compile(["Agent"]));
        Assert.Equal("A rule of role 'Base' has no actions.", exception.Message);
    }

    [Fact]
    public void WhenARoleIncludesAnUnknownRole_ThenOnlyPrincipalsReachingItCannotCompile()
    {
        // Arrange
        var definition = Define([Role("Reader", allow: [Rule(Read)]), Role("Agent", includes: ["Missing"]), Role("Top", includes: ["Agent"])]);

        // Act
        var reader = definition.Compile(["Reader"]);
        var agentException = Assert.Throws<AuthorizationException>(() => definition.Compile(["Agent"]));
        var topException = Assert.Throws<AuthorizationException>(() => definition.Compile(["Top"]));

        // Assert
        Assert.True(reader.CanRead(Member(Create().Wifi!, nameof(Wifi.Ssid))));
        Assert.Equal("Role 'Agent' includes 'Missing', which is not defined.", agentException.Message);
        Assert.Equal("Role 'Agent' includes 'Missing', which is not defined.", topException.Message);
    }

    [Fact]
    public void WhenRolesFormACycle_ThenExactlyThePrincipalsReachingItCannotCompile()
    {
        // Arrange
        var definition = Define(
        [
            Role("Reader", allow: [Rule(Read)]),
            Role("A", includes: ["B"]),
            Role("B", includes: ["A"]),
            Role("Entry", includes: ["Reader", "B"])
        ]);

        // Act
        var reader = definition.Compile(["Reader"]);
        var fromA = Assert.Throws<AuthorizationException>(() => definition.Compile(["A"]));
        var fromB = Assert.Throws<AuthorizationException>(() => definition.Compile(["B"]));
        var fromEntry = Assert.Throws<AuthorizationException>(() => definition.Compile(["Entry"]));

        // Assert
        Assert.True(reader.CanRead(Member(Create().Wifi!, nameof(Wifi.Ssid))));
        Assert.Equal("Role 'A' includes itself: A > B > A.", fromA.Message);
        Assert.Equal("Role 'B' includes itself: B > A > B.", fromB.Message);
        Assert.Equal("Role 'B' includes itself: B > A > B.", fromEntry.Message);
    }

    [Fact]
    public void WhenAChainIsNestedTooDeep_ThenOnlyPrincipalsReachingBeyondTheLimitCannotCompile()
    {
        // Arrange
        var chain = Enumerable.Range(1, 65)
            .Select(index => index < 65 ? Role($"Role{index}", includes: [$"Role{index + 1}"]) : Role($"Role{index}", allow: [Rule(Read)]))
            .ToArray();
        var definition = Define([.. chain, Role("Role0", includes: ["Role1"])]);

        // Act
        var fromRole1 = definition.Compile(["Role1"]);
        var fromRole0 = Assert.Throws<AuthorizationException>(() => definition.Compile(["Role0"]));

        // Assert
        Assert.True(fromRole1.CanRead(Member(Create().Wifi!, nameof(Wifi.Ssid))));
        Assert.Equal("Role 'Role65' is nested more than 64 levels deep.", fromRole0.Message);
    }

    [Fact]
    public void WhenARoleIsDefinedTwice_ThenCreateThrows()
    {
        // Act & Assert
        var exception = Assert.Throws<AuthorizationException>(() => Define([Role("Reader"), Role("Reader")]));
        Assert.Equal("Role 'Reader' is defined more than once.", exception.Message);
    }

    [Fact]
    public void WhenASystemDenyRuleIsInvalid_ThenCreateThrows()
    {
        // Act & Assert
        var exception = Assert.Throws<AuthorizationException>(
            () => AuthorizationDefinition.Create([Role("Reader")], [Rule([], tags: ["secret"])], KnownActions, SlashPaths, new Models.Home(), TestTags.Default));
        Assert.Equal("A rule of the system rules has no actions.", exception.Message);
    }

    [Theory]
    [InlineData("Writer", "Role 'Writer' is not defined.")]
    [InlineData(" ", "A policy names the role ' ', which is empty or has leading or trailing whitespace or an invisible character.")]
    public void WhenAPrincipalRoleNameIsUnknownOrEmpty_ThenCompileThrowsSayingWhy(string roleName, string expectedMessage)
    {
        // Arrange
        var definition = Define([Role("Reader", allow: [Rule(Read)])]);

        // Act & Assert
        var exception = Assert.Throws<AuthorizationException>(() => definition.Compile([roleName]));
        Assert.Equal(expectedMessage, exception.Message);
    }

    [Fact]
    public void WhenOneDefinitionCompilesSeveralPrincipals_ThenEachPolicyHasOnlyItsOwnRoles()
    {
        // Arrange
        var home = Create();
        var ssid = Member(home.Wifi!, nameof(Wifi.Ssid));
        var definition = Define(
        [
            Role("Reader", allow: [Rule(Read, tags: ["state"])]),
            Role("Writer", allow: [Rule([PermissionAction.Write], tags: ["state"])]),
            Role("Operator", includes: ["Reader", "Writer"])
        ]);

        // Act
        var reader = definition.Compile(["Reader"]);
        var writer = definition.Compile(["Writer"]);
        var operatorPolicy = definition.Compile(["Operator"]);

        // Assert
        Assert.True(reader.CanRead(ssid));
        Assert.False(reader.CanWrite(ssid));
        Assert.False(writer.CanRead(ssid));
        Assert.True(writer.CanWrite(ssid));
        Assert.True(operatorPolicy.CanRead(ssid));
        Assert.True(operatorPolicy.CanWrite(ssid));
        Assert.Equal("Reader", operatorPolicy.Explain(ssid, PermissionAction.Read).AllowedBy?.Name);
        Assert.Equal("Writer", operatorPolicy.Explain(ssid, PermissionAction.Write).AllowedBy?.Name);
    }

    [Fact]
    public void WhenOneDefinitionCompilesSeveralPrincipals_ThenTheSystemDenyRulesApplyToEach()
    {
        // Arrange
        var home = Create();
        var password = Member(home.Wifi!, nameof(Wifi.Password));
        var definition = AuthorizationDefinition.Create(
            [Role("Reader", allow: [Rule(Read)]), Role("Admin", allow: [Rule(Read)])],
            [Rule(Read, tags: ["secret"])],
            KnownActions,
            SlashPaths,
            home,
            TestTags.Default);

        // Act
        var reader = definition.Compile(["Reader"]);
        var admin = definition.Compile(["Admin"]);

        // Assert
        Assert.False(reader.CanRead(password));
        Assert.False(admin.CanRead(password));
        Assert.True(admin.CanRead(Member(home.Wifi!, nameof(Wifi.Ssid))));
    }

    [Fact]
    public void WhenTheTagProviderIsNull_ThenCreateThrows()
    {
        // Act & Assert
        var exception = Assert.Throws<ArgumentNullException>(
            () => AuthorizationDefinition.Create([], [], KnownActions, SlashPaths, new Models.Home(), null!));
        Assert.Equal("tagProvider", exception.ParamName);
    }

    [Fact]
    public void WhenAnApplicationWithoutTagsHasARuleWithATag_ThenCompileOfThatRoleThrows()
    {
        // Arrange
        AuthorizationRole[] roles = [Role("Reader", deny: [Rule(Read, tags: ["secret"])]), Role("Writer", allow: [Rule(Write)])];
        var definition = AuthorizationDefinition.Create(
            roles, [], KnownActions, SlashPaths, new Models.Home(), new DelegateTagProvider(_ => [], [], []));

        // Act & Assert
        var exception = Assert.Throws<AuthorizationException>(() => definition.Compile(["Reader"]));
        Assert.Equal("Tag 'secret' of role 'Reader' is unknown; the tag provider declares no tags.", exception.Message);
        Assert.True(definition.Compile(["Writer"]).CanWrite(Member(Create().Wifi!, nameof(Wifi.Ssid))));
    }

    [Fact]
    public void WhenARoleRuleNamesAnUnknownTag_ThenCompileOfThatRoleThrowsNamingTheDeclaredTags()
    {
        // Arrange
        var role = Role("Reader", deny: [Rule(Read, tags: ["secrets"])]);
        var definition = AuthorizationDefinition.Create(
            [role], [], [], SlashPaths, new Models.Home(), new DelegateTagProvider(_ => [], ["secret", "state"], ["unfiltered"]));

        // Act & Assert
        var exception = Assert.Throws<AuthorizationException>(() => definition.Compile(["Reader"]));
        Assert.Equal("Tag 'secrets' of role 'Reader' is unknown; the tags are secret, state, unfiltered.", exception.Message);
    }

    [Fact]
    public void WhenATagDiffersFromADeclaredTagInCase_ThenTheRoleCompiles()
    {
        // Arrange
        var role = Role("Reader", deny: [Rule(Read, tags: ["SECRET", "Unfiltered"])]);
        var definition = AuthorizationDefinition.Create(
            [role], [], [], SlashPaths, new Models.Home(), new DelegateTagProvider(_ => [], ["secret"], ["unfiltered"]));

        // Act
        var exception = Record.Exception(() => definition.Compile(["Reader"]));

        // Assert
        Assert.Null(exception);
    }

    [Fact]
    public void WhenASystemDenyRuleNamesAnUnknownTag_ThenCreateThrows()
    {
        // Act & Assert
        var exception = Assert.Throws<AuthorizationException>(() => AuthorizationDefinition.Create(
            [], [Rule(Read, tags: ["secrets"])], [], SlashPaths, new Models.Home(), new DelegateTagProvider(_ => [], ["secret"])));
        Assert.Equal("Tag 'secrets' of the system rules is unknown; the tags are secret.", exception.Message);
    }

    [Theory]
    [InlineData(null, false, "The tag provider declares the opt-out tag '', which is empty or has leading or trailing whitespace or an invisible character.")]
    [InlineData("", false, "The tag provider declares the opt-out tag '', which is empty or has leading or trailing whitespace or an invisible character.")]
    [InlineData(null, true, "The tag provider declares the opt-in tag '', which is empty or has leading or trailing whitespace or an invisible character.")]
    [InlineData("", true, "The tag provider declares the opt-in tag '', which is empty or has leading or trailing whitespace or an invisible character.")]
    public void WhenADeclaredTagIsInvalid_ThenCreateThrows(string? tag, bool isOptIn, string expectedMessage)
    {
        // Arrange
        var provider = isOptIn ? new DelegateTagProvider(_ => [], [], [tag!]) : new DelegateTagProvider(_ => [], [tag!], []);

        // Act & Assert
        var exception = Assert.Throws<AuthorizationException>(() => AuthorizationDefinition.Create(
            [], [], [], SlashPaths, new Models.Home(), provider));
        Assert.Equal(expectedMessage, exception.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhenTheDeclaredTagsAreEmpty_ThenARuleWithATagFailsItsRole(bool isDefaultArray)
    {
        // Arrange
        ImmutableArray<string> declaredTags = isDefaultArray ? default : [];
        var definition = AuthorizationDefinition.Create(
            [Role("Reader", deny: [Rule(Read, tags: ["secret"])])], [], [], SlashPaths, new Models.Home(), new DelegateTagProvider(_ => [], declaredTags, declaredTags));

        // Act & Assert
        var exception = Assert.Throws<AuthorizationException>(() => definition.Compile(["Reader"]));
        Assert.Equal("Tag 'secret' of role 'Reader' is unknown; the tag provider declares no tags.", exception.Message);
    }

    [Fact]
    public void WhenTheSystemDenyRulesAreADefaultArray_ThenTheyAreEmpty()
    {
        // Arrange
        var home = Create();
        var definition = AuthorizationDefinition.Create([Role("Reader", allow: [Rule(Read)])], default(ImmutableArray<PermissionRule>), KnownActions, SlashPaths, home, TestTags.Default);

        // Act
        var policy = definition.Compile(["Reader"]);

        // Assert
        Assert.True(policy.CanRead(Member(home.Wifi!, nameof(Wifi.Password))));
    }

    [Fact]
    public void WhenTheRolesKnownActionsAndRoleNamesAreDefaultArrays_ThenTheyAreEmpty()
    {
        // Arrange
        var member = Member(Create().Wifi!, nameof(Wifi.Ssid));

        // Act
        var policy = AuthorizationDefinition
            .Create(default(ImmutableArray<AuthorizationRole>), [], default(ImmutableArray<PermissionAction>), SlashPaths, new Models.Home(), TestTags.Default)
            .Compile(default(ImmutableArray<string>));

        // Assert
        Assert.False(policy.CanRead(member));
        Assert.Throws<ArgumentException>(() => policy.IsAllowed(member, Execute));
    }

    private static AuthorizationDefinition Define(AuthorizationRole[] roles)
        => AuthorizationDefinition.Create(roles, [], KnownActions, SlashPaths, new Models.Home(), TestTags.Default);
}
