using System.Collections.Immutable;
using Namotion.Interceptor.Authorization.Tests.Models;
using Namotion.Interceptor.Registry.Abstractions;
using static Namotion.Interceptor.Authorization.Tests.Policies;
using static Namotion.Interceptor.Authorization.Tests.TestGraph;

namespace Namotion.Interceptor.Authorization.Tests.Rules;

public class OptInTagTests
{
    private static readonly ImmutableArray<string> SecretTags = ["unfiltered"];
    private static readonly ImmutableArray<string> BothTags = ["unfiltered", "chat"];
    private static readonly ImmutableArray<string> PlainTags = ["plain"];

    /// <summary>Secret is tagged unfiltered, Both unfiltered and chat, Plain plain; unfiltered and chat are opt-in tags.</summary>
    private static readonly IMemberTagProvider Tags = CreateTagProvider(optOutTags: ["plain"], optInTags: ["unfiltered", "chat"]);

    [Fact]
    public void WhenAnAllowRuleWithoutSelectorsMatchesAnOptInMember_ThenItIsNotAllowed()
    {
        // Arrange
        var vault = CreateVault();
        var policy = CompilePolicy(vault, Role("Reader", allow: [Rule(Read)]));

        // Act
        var canReadSecret = policy.CanRead(Member(vault, nameof(Vault.Secret)));
        var canReadPlain = policy.CanRead(Member(vault, nameof(Vault.Plain)));

        // Assert
        Assert.False(canReadSecret);
        Assert.True(canReadPlain);
    }

    [Fact]
    public void WhenAnAllowRuleNamesTheOptInTag_ThenItIsAllowed()
    {
        // Arrange
        var vault = CreateVault();
        var policy = CompilePolicy(vault, Role("Reader", allow: [Rule(Read, tags: ["UNFILTERED"])]));

        // Act
        var canReadSecret = policy.CanRead(Member(vault, nameof(Vault.Secret)));

        // Assert
        Assert.True(canReadSecret);
    }

    [Fact]
    public void WhenAnAllowRuleSelectsAnOptInMemberByPathOnly_ThenItIsNotAllowed()
    {
        // Arrange
        var vault = CreateVault();
        var policy = CompilePolicy(vault, Role("Reader", allow: [Rule(Read, paths: ["Secret", "**/Plain"])]));

        // Act
        var canReadSecret = policy.CanRead(Member(vault, nameof(Vault.Secret)));
        var canReadPlain = policy.CanRead(Member(vault, nameof(Vault.Plain)));

        // Assert
        Assert.False(canReadSecret);
        Assert.True(canReadPlain);
    }

    [Fact]
    public void WhenAnAllowRuleSelectsAnOptInMemberByTypeOnly_ThenItIsNotAllowed()
    {
        // Arrange
        var vault = CreateVault();
        var policy = CompilePolicy(vault, Role("Reader", allow: [Rule(Read, types: [typeof(Vault).FullName!])]));

        // Act
        var canReadSecret = policy.CanRead(Member(vault, nameof(Vault.Secret)));
        var canReadPlain = policy.CanRead(Member(vault, nameof(Vault.Plain)));

        // Assert
        Assert.False(canReadSecret);
        Assert.True(canReadPlain);
    }

    [Fact]
    public void WhenAMemberHasTwoOptInTagsAndTheRuleNamesOne_ThenItIsNotAllowed()
    {
        // Arrange
        var vault = CreateVault();
        var namesOne = CompilePolicy(vault, Role("Reader", allow: [Rule(Read, tags: ["unfiltered"])]));
        var namesBoth = CompilePolicy(vault, Role("Reader", allow: [Rule(Read, tags: ["unfiltered", "chat"])]));

        // Act
        var canReadWhenOneIsNamed = namesOne.CanRead(Member(vault, nameof(Vault.Both)));
        var canReadWhenBothAreNamed = namesBoth.CanRead(Member(vault, nameof(Vault.Both)));

        // Assert
        Assert.False(canReadWhenOneIsNamed);
        Assert.True(canReadWhenBothAreNamed);
    }

    [Fact]
    public void WhenADenyRuleWithoutTagsMatchesAnOptInMember_ThenItIsDenied()
    {
        // Arrange
        var vault = CreateVault();
        var policy = CompilePolicy(vault, Role("Reader", allow: [Rule(Read, tags: ["unfiltered"])], deny: [Rule(Read, paths: ["**/Secret"])]));

        // Act
        var decision = policy.Explain(Member(vault, nameof(Vault.Secret)), PermissionAction.Read);

        // Assert
        Assert.False(decision.IsAllowed);
        Assert.NotNull(decision.AllowedByRule);
        Assert.NotNull(decision.DeniedByRule);
    }

    [Fact]
    public void WhenAnIncludedRoleNamesTheOptInTag_ThenTheIncludingRoleCoversIt()
    {
        // Arrange
        var vault = CreateVault();
        var logReader = Role("LogReader", allow: [Rule(Read, tags: ["unfiltered"])]);
        var reader = Role("Reader", allow: [Rule(Read)], includes: ["LogReader"]);
        var policy = CompileDefinition(vault, logReader, reader).Compile(["Reader"]);

        // Act
        var canReadSecret = policy.CanRead(Member(vault, nameof(Vault.Secret)));

        // Assert
        Assert.True(canReadSecret);
    }

    [Fact]
    public void WhenASubjectHasOnlyUncoveredOptInMembers_ThenItIsNotReadable()
    {
        // Arrange
        var vault = CreateVault();
        var byPath = CompilePolicy(vault, Role("Reader", allow: [Rule(Read, paths: ["**/Secret", "**/Both"])]));
        var byTag = CompilePolicy(vault, Role("Reader", allow: [Rule(Read, tags: ["unfiltered"])]));

        // Act
        var decision = byPath.ExplainReadable(Registered(vault));
        var isReadableWhenTheTagIsNamed = byTag.IsReadable(Registered(vault));

        // Assert
        Assert.False(decision.IsReadable);
        Assert.False(decision.HasReadableMember);
        Assert.True(isReadableWhenTheTagIsNamed);
    }

    [Fact]
    public void WhenATagIsBothOptOutAndOptIn_ThenCreateThrows()
    {
        // Arrange
        var vault = CreateVault();
        var provider = CreateTagProvider(optOutTags: ["plain", "Unfiltered"], optInTags: ["unfiltered", "chat"]);

        // Act & Assert
        var exception = Assert.Throws<AuthorizationException>(() => AuthorizationDefinition.Create(
            [], [], KnownActions, SlashPaths, vault, provider));
        Assert.Equal("Tag 'unfiltered' is both an opt-out and an opt-in tag.", exception.Message);
    }

    [Fact]
    public void WhenARuleNamesATagTheProviderDoesNotDeclare_ThenCompileOfThatRoleThrows()
    {
        // Arrange
        var vault = CreateVault();
        var definition = CompileDefinition(vault, Role("Reader", allow: [Rule(Read, tags: ["audit"])]));

        // Act & Assert
        var exception = Assert.Throws<AuthorizationException>(() => definition.Compile(["Reader"]));
        Assert.Equal("Tag 'audit' of role 'Reader' is unknown; the tags are plain, unfiltered, chat.", exception.Message);
    }

    [Fact]
    public void WhenADescribedMemberCarriesAnOptInTag_ThenOnlyARuleNamingItAllowsIt()
    {
        // Arrange
        var vault = CreateVault();
        var withoutTags = CompilePolicy(vault, Role("Reader", allow: [Rule(Read)]));
        var namingTheTag = CompilePolicy(vault, Role("Reader", allow: [Rule(Read, tags: ["unfiltered"])]));
        var description = new MemberDescription(Registered(vault), SecretTags, "Added");

        // Act
        var isAllowedWithoutTags = withoutTags.IsAllowed(description, PermissionAction.Read);
        var isAllowedNamingTheTag = namingTheTag.IsAllowed(description, PermissionAction.Read);

        // Assert
        Assert.False(isAllowedWithoutTags);
        Assert.True(isAllowedNamingTheTag);
    }

    [Fact]
    public void WhenThereAreMoreThan64OptInTags_ThenCreateThrows()
    {
        // Arrange
        var vault = CreateVault();
        var tags = Enumerable.Range(0, 65).Select(index => $"tag{index}").ToArray();

        // Act & Assert
        var atLimit = AuthorizationDefinition.Create([], [], KnownActions, SlashPaths, vault, CreateTagProvider([], [.. tags[..64]]));
        var exception = Assert.Throws<AuthorizationException>(() => AuthorizationDefinition.Create(
            [], [], KnownActions, SlashPaths, vault, CreateTagProvider([], [.. tags])));

        Assert.NotNull(atLimit);
        Assert.Contains("64", exception.Message);
    }

    [Fact]
    public void WhenAnAllowRuleWasRejectedOnlyForTheOptInTag_ThenExplainNamesIt()
    {
        // Arrange
        var vault = CreateVault();
        var policy = CompilePolicy(vault, Role("Reader", allow: [Rule(Read, paths: ["**/Secret"])]));
        var secret = Member(vault, nameof(Vault.Secret));

        // Act
        var rejected = policy.Explain(secret, PermissionAction.Read);
        var noMatch = policy.Explain(secret, PermissionAction.Write);

        // Assert
        Assert.False(rejected.IsAllowed);
        Assert.Null(rejected.AllowedByRule);
        Assert.Equal("unfiltered", rejected.UncoveredOptInTag);
        Assert.Null(noMatch.UncoveredOptInTag);
    }

    [Fact]
    public void WhenAnAllowRuleNamesTheOptInTagButItsPathDoesNotMatch_ThenItIsNotAllowed()
    {
        // Arrange
        var vault = CreateVault();
        var pathMisses = CompilePolicy(vault, Role("Reader", allow: [Rule(Read, tags: ["unfiltered"], paths: ["Rooms/**"])]));
        var pathMatches = CompilePolicy(vault, Role("Reader", allow: [Rule(Read, tags: ["unfiltered"], paths: ["Secret"])]));
        var secret = Member(vault, nameof(Vault.Secret));

        // Act
        var canReadWhenThePathMisses = pathMisses.CanRead(secret);
        var canReadWhenThePathMatches = pathMatches.CanRead(secret);

        // Assert
        Assert.False(canReadWhenThePathMisses);
        Assert.True(canReadWhenThePathMatches);
    }

    [Fact]
    public void WhenAnAllowRuleMissesTheOptInTagAndItsPath_ThenExplainNamesNoUncoveredTag()
    {
        // Arrange
        var vault = CreateVault();
        var policy = CompilePolicy(vault, Role("Reader", allow: [Rule(Read, paths: ["Rooms/**"])]));

        // Act
        var decision = policy.Explain(Member(vault, nameof(Vault.Secret)), PermissionAction.Read);

        // Assert
        Assert.False(decision.IsAllowed);
        Assert.Null(decision.AllowedByRule);
        Assert.Null(decision.UncoveredOptInTag);
    }

    [Fact]
    public void WhenAnotherAllowRuleCoversTheOptInMember_ThenExplainNamesNoUncoveredTag()
    {
        // Arrange
        var vault = CreateVault();
        var policy = CompilePolicy(vault, Role("Reader", allow: [Rule(Read), Rule(Read, tags: ["unfiltered"])]));

        // Act
        var decision = policy.Explain(Member(vault, nameof(Vault.Secret)), PermissionAction.Read);

        // Assert
        Assert.True(decision.IsAllowed);
        Assert.Null(decision.UncoveredOptInTag);
    }

    [Fact]
    public void WhenTheProviderSpellsTheOptInTagInAnotherCase_ThenOnlyARuleNamingItCoversIt()
    {
        // Arrange
        var vault = CreateVault();
        ImmutableArray<string> upperCaseTags = ["UNFILTERED"];
        var provider = new DelegateTagProvider(_ => upperCaseTags, ["plain"], ["unfiltered", "chat"]);
        var withoutTags = AuthorizationDefinition.Create([Role("Reader", allow: [Rule(Read)])], [], KnownActions, SlashPaths, vault, provider).Compile(["Reader"]);
        var namingTheTag = AuthorizationDefinition.Create([Role("Reader", allow: [Rule(Read, tags: ["unfiltered"])])], [], KnownActions, SlashPaths, vault, provider).Compile(["Reader"]);
        var secret = Member(vault, nameof(Vault.Secret));

        // Act
        var canReadWithoutTags = withoutTags.CanRead(secret);
        var canReadNamingTheTag = namingTheTag.CanRead(secret);

        // Assert
        Assert.False(canReadWithoutTags);
        Assert.True(canReadNamingTheTag);
    }

    [Theory]
    [InlineData(nameof(Vault.Secret), true)]
    [InlineData(nameof(Vault.Plain), true)]
    [InlineData(nameof(Vault.Both), false)]
    public void WhenADefinitionHasOptInTags_ThenCanReadAllocatesNothing(string memberName, bool expected)
    {
        // Arrange
        var vault = CreateVault();
        var policy = CompilePolicy(vault, Role("Reader", allow: [Rule(Read), Rule(Read, tags: ["unfiltered"])], deny: [Rule(Read, paths: ["Rooms/**"])]));
        var member = Member(vault, memberName);
        var expectedAnswers = policy.CanRead(member) == expected ? 1 : 0;

        // Act
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++)
        {
            expectedAnswers += policy.CanRead(member) == expected ? 1 : 0;
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        // Assert
        Assert.Equal(101, expectedAnswers);
        Assert.Equal(0, allocated);
    }

    [Fact]
    public void WhenARuleRepeatsATagInAnotherCase_ThenItStillDoesNotCoverAnOptInTagItDoesNotName()
    {
        // Arrange: the rule names as many tags as the member carries, but only one distinct tag
        var vault = CreateVault();
        ImmutableArray<string> plainAndUnfiltered = ["plain", "unfiltered"];
        var provider = new DelegateTagProvider(_ => plainAndUnfiltered, ["plain"], ["unfiltered"]);
        var policy = AuthorizationDefinition.Create([Role("Reader", allow: [Rule(Read, tags: ["plain", "PLAIN"])])], [], KnownActions, SlashPaths, vault, provider).Compile(["Reader"]);

        // Act
        var canRead = policy.CanRead(Member(vault, nameof(Vault.Secret)));

        // Assert
        Assert.False(canRead);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhenADefinitionHasOptInTags_ThenABrowseOfTheGraphAllocatesNothing(bool withReadPathDeny)
    {
        // Arrange: IsOn carries the opt-in tag, so the allow rule naming state is rejected for it and the next rule
        // naming the opt-in tag covers it; a read deny with paths also builds the paths of every subject on the walk
        var home = TestGraph.Create();
        ImmutableArray<string> state = ["state"];
        ImmutableArray<string> subjects = ["subjects"];
        ImmutableArray<string> unfiltered = ["state", "unfiltered"];
        var provider = new DelegateTagProvider(
            member =>
            {
                if (member.CanContainSubjects)
                {
                    return subjects;
                }

                return member.Name == nameof(Light.IsOn) ? unfiltered : state;
            },
            ["state", "subjects"],
            ["unfiltered"]);
        var role = Role(
            "Reader",
            allow: [Rule(Read, tags: ["state"]), Rule(Read, tags: ["subjects"]), Rule(Read, tags: ["unfiltered"])],
            deny: withReadPathDeny ? [Rule(Read, paths: ["Rooms[Garage]/**"])] : []);
        var policy = Policies.Compile([role], ["Reader"], [], provider, root: home);
        var graph = GetSubjects(home);
        var expectedReadable = Browse(policy, graph);

        // Act
        var before = GC.GetAllocatedBytesForCurrentThread();
        var matchingBrowses = 0;
        for (var i = 0; i < 10; i++)
        {
            matchingBrowses += Browse(policy, graph) == expectedReadable ? 1 : 0;
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        // Assert
        Assert.True(policy.CanRead(Member(home.Rooms["Kitchen"].Lights["Ceiling"], nameof(Light.IsOn))));
        Assert.True(expectedReadable > graph.Length);
        Assert.Equal(10, matchingBrowses);
        Assert.Equal(0, allocated);
    }

    private static RegisteredSubject[] GetSubjects(Home home)
    {
        var subjects = new List<RegisteredSubject> { Registered(home), Registered(home.Wifi!) };
        foreach (var room in home.Rooms.Values)
        {
            subjects.Add(Registered(room));
            if (room.Sensor is not null)
            {
                subjects.Add(Registered(room.Sensor));
            }

            subjects.AddRange(room.Lights.Values.Select(light => Registered(light)));
        }

        return [.. subjects];
    }

    private static int Browse(AuthorizationPolicy policy, RegisteredSubject[] subjects)
    {
        var readable = 0;
        foreach (var subject in subjects)
        {
            if (!policy.IsReadable(subject))
            {
                continue;
            }

            foreach (var member in subject.Properties)
            {
                readable += policy.CanRead(member) ? 1 : 0;
            }
        }

        return readable;
    }

    private static Vault CreateVault() => new(CreateContext());

    private static AuthorizationPolicy CompilePolicy(Vault root, AuthorizationRole role)
        => CompileDefinition(root, role).Compile([role.Name]);

    private static AuthorizationDefinition CompileDefinition(Vault root, params AuthorizationRole[] roles)
        => AuthorizationDefinition.Create(roles, [], KnownActions, SlashPaths, root, Tags);

    private static DelegateTagProvider CreateTagProvider(ImmutableArray<string> optOutTags, ImmutableArray<string> optInTags)
        => new(member => member.Name switch
        {
            nameof(Vault.Secret) => SecretTags,
            nameof(Vault.Both) => BothTags,
            nameof(Vault.Plain) => PlainTags,
            _ => []
        }, optOutTags, optInTags);
}
