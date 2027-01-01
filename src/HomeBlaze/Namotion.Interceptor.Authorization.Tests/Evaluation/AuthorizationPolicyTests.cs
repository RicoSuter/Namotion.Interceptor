using System.Collections.Immutable;
using Namotion.Interceptor.Authorization.Tests.Models;
using Namotion.Interceptor.Registry.Paths;
using Namotion.Interceptor.Testing;
using static Namotion.Interceptor.Authorization.Tests.Policies;
using static Namotion.Interceptor.Authorization.Tests.TestGraph;

namespace Namotion.Interceptor.Authorization.Tests.Evaluation;

public class AuthorizationPolicyTests
{
    [Fact]
    public void WhenGraphIsBuilt_ThenMembersHaveTheExpectedPaths()
    {
        // Arrange
        var home = Create();

        // Act
        var brightness = Member(home.Rooms["Kitchen"].Lights["Ceiling"], nameof(Light.Brightness));
        var unit = Attribute(home.Rooms["Kitchen"].Sensor!, nameof(Sensor.Temperature), "Unit");

        // Assert
        Assert.Equal("Rooms[Kitchen]/Lights[Ceiling]/Brightness", brightness.TryGetPath(Policies.SlashPaths, null));
        Assert.True(unit.IsAttribute);
        Assert.Equal("Unit", unit.BrowseName);
    }

    [Fact]
    public void WhenNoRuleMatches_ThenActionIsDenied()
    {
        // Arrange
        var home = Create();
        var policy = Compile(Role("Empty"));

        // Act
        var canReadSsid = policy.CanRead(Member(home.Wifi!, nameof(Wifi.Ssid)));

        // Assert
        Assert.False(canReadSsid);
    }

    [Fact]
    public void WhenAllowRuleWithTagMatches_ThenActionIsAllowedAndOthersAreNot()
    {
        // Arrange
        var home = Create();
        var policy = Compile(Role("Reader", allow: [Rule(Read, tags: ["state"])]));
        var brightness = Member(home.Rooms["Kitchen"].Lights["Ceiling"], nameof(Light.Brightness));

        // Act
        var canReadBrightness = policy.CanRead(brightness);
        var canWriteBrightness = policy.CanWrite(brightness);
        var isAllowedBrightness = policy.IsAllowed(brightness, Execute);

        // Assert
        Assert.True(canReadBrightness);
        Assert.False(canWriteBrightness);
        Assert.False(isAllowedBrightness);
    }

    [Fact]
    public void WhenDenyRuleMatches_ThenDenyWinsOverAllow()
    {
        // Arrange
        var home = Create();
        var policy = Compile(Role("Reader", allow: [Rule(Read)], deny: [Rule(Read, tags: ["secret"])]));

        // Act
        var canReadSsid = policy.CanRead(Member(home.Wifi!, nameof(Wifi.Ssid)));
        var canReadPassword = policy.CanRead(Member(home.Wifi!, nameof(Wifi.Password)));

        // Assert
        Assert.True(canReadSsid);
        Assert.False(canReadPassword);
    }

    [Fact]
    public void WhenDenyIsInAnIncludedRole_ThenIncludingRoleCannotAllowItBack()
    {
        // Arrange
        var home = Create();
        var reader = Role("Reader", allow: [Rule(Read)], deny: [Rule(Read, tags: ["secret"])]);
        var admin = Role("Admin", allow: [Rule(Read, paths: ["**/Password"])], includes: ["Reader"]);
        var policy = Compile([reader, admin], ["Admin"], systemDeny: []);

        // Act
        var canReadPassword = policy.CanRead(Member(home.Wifi!, nameof(Wifi.Password)));

        // Assert
        Assert.False(canReadPassword);
    }

    [Fact]
    public void WhenSeveralRolesAreNamed_ThenTheirRulesCombine()
    {
        // Arrange
        var home = Create();
        var reader = Role("Reader", allow: [Rule(Read, tags: ["state"])]);
        var writer = Role("Writer", allow: [Rule(Write, types: [typeof(ILight).FullName!])]);
        var policy = Compile([reader, writer], ["Reader", "Writer"], systemDeny: []);
        var brightness = Member(home.Rooms["Kitchen"].Lights["Ceiling"], nameof(Light.Brightness));

        // Act
        var canReadBrightness = policy.CanRead(brightness);
        var canWriteBrightness = policy.CanWrite(brightness);

        // Assert
        Assert.True(canReadBrightness);
        Assert.True(canWriteBrightness);
    }

    [Fact]
    public void WhenALocationIndependentPatternEndsInASegmentGlob_ThenOnlyMatchingMembersAreAllowed()
    {
        // Arrange
        var home = Create();
        var policy = Compile(Role("Reader", allow: [Rule(Read, paths: ["**/Bright*"])]));
        var light = home.Rooms["Kitchen"].Lights["Ceiling"];

        // Act
        var canReadLightBrightness = policy.CanRead(Member(light, nameof(Light.Brightness)));
        var canReadLightIsOn = policy.CanRead(Member(light, nameof(Light.IsOn)));

        // Assert
        Assert.True(canReadLightBrightness);
        Assert.False(canReadLightIsOn);
    }

    [Fact]
    public void WhenADenyNamesANestedTypeByItsFullName_ThenItsSubjectsAreDenied()
    {
        // Arrange
        var nested = new Outer.Nested(CreateContext());
        var policy = Compile(nested, Role("Operator", allow: [Rule(Write)], deny: [Rule(Write, types: [typeof(Outer.Nested).FullName!])]));

        // Act
        var canWriteIsOn = policy.CanWrite(Member(nested, nameof(Outer.Nested.IsOn)));

        // Assert
        Assert.Equal("Namotion.Interceptor.Authorization.Tests.Models.Outer+Nested", typeof(Outer.Nested).FullName);
        Assert.False(canWriteIsOn);
    }

    [Theory]
    [InlineData("Namotion.Interceptor.Authorization.Tests.Models.ILight")]
    [InlineData("Namotion.Interceptor.Authorization.Tests.Models.Light")]
    public void WhenTypeIsNamed_ThenSubjectsAssignableToItMatch(string typeName)
    {
        // Arrange
        var home = Create();
        var policy = Compile(Role("Reader", allow: [Rule(Read, types: [typeName])]));

        // Act
        var canReadCeilingIsOn = policy.CanRead(Member(home.Rooms["Kitchen"].Lights["Ceiling"], nameof(Light.IsOn)));
        var canReadKitchenTemperature = policy.CanRead(Member(home.Rooms["Kitchen"].Sensor!, nameof(Sensor.Temperature)));

        // Assert
        Assert.True(canReadCeilingIsOn);
        Assert.False(canReadKitchenTemperature);
    }

    [Fact]
    public void WhenRuleHasSeveralTags_ThenMemberMustCarryAll()
    {
        // Arrange
        var home = Create();
        var policy = Compile(Role("Reader", allow: [Rule(Read, tags: ["state", "SECRET"])]));

        // Act
        var canReadPassword = policy.CanRead(Member(home.Wifi!, nameof(Wifi.Password)));
        var canReadSsid = policy.CanRead(Member(home.Wifi!, nameof(Wifi.Ssid)));

        // Assert
        Assert.True(canReadPassword);
        Assert.False(canReadSsid);
    }

    [Fact]
    public void WhenSystemDenyRuleMatches_ThenNoRoleAllowsIt()
    {
        // Arrange
        var home = Create();
        var policy = Compile([Role("Reader", allow: [Rule(Read)])], ["Reader"], systemDeny: [Rule(Read, tags: ["secret"])]);

        // Act
        var canReadPassword = policy.CanRead(Member(home.Wifi!, nameof(Wifi.Password)));
        var canReadSsid = policy.CanRead(Member(home.Wifi!, nameof(Wifi.Ssid)));

        // Assert
        Assert.False(canReadPassword);
        Assert.True(canReadSsid);
    }

    [Fact]
    public void WhenRuleNamesAnUnknownAction_ThenCompileThrows()
    {
        // Arrange
        var role = Role("Reader", allow: [Rule([new PermissionAction("histroy")])]);

        // Act
        var exception = Assert.Throws<AuthorizationException>(() => Compile(role));

        // Assert
        Assert.Equal("Action 'histroy' of role 'Reader' is not a known action.", exception.Message);
    }

    [Fact]
    public void WhenRuleHasNoActions_ThenCompileThrows()
    {
        // Arrange
        var role = Role("Reader", allow: [Rule([], tags: ["state"])]);

        // Act
        var exception = Assert.Throws<AuthorizationException>(() => Compile(role));

        // Assert
        Assert.Equal("A rule of role 'Reader' has no actions.", exception.Message);
    }

    [Theory]
    [InlineData("tag")]
    [InlineData("path")]
    public void WhenRuleHasAnEmptySelectorValue_ThenCompileThrows(string kind)
    {
        // Arrange
        var rule = kind == "tag" ? Rule(Read, tags: [" "]) : Rule(Read, paths: [" "]);
        var role = Role("Reader", allow: [rule]);

        // Act
        var exception = Assert.Throws<AuthorizationException>(() => Compile(role));

        // Assert
        Assert.Equal($"A rule of role 'Reader' has the {kind} ' ', which is empty or has leading or trailing whitespace or an invisible character.", exception.Message);
    }

    [Fact]
    public void WhenARuleIsNull_ThenCompileThrowsNamingTheRole()
    {
        // Arrange
        var role = new AuthorizationRole { Name = "Reader", Allow = [null!] };

        // Act
        var exception = Assert.Throws<AuthorizationException>(() => Compile(role));

        // Assert
        Assert.Equal("A rule of role 'Reader' is null.", exception.Message);
    }

    [Fact]
    public void WhenARoleNamedSystemAllows_ThenTheSystemDenyRulesStillDeny()
    {
        // Arrange
        var home = Create();
        var system = Role("system", allow: [Rule(Read), Rule(Read, tags: ["secret"])]);

        // Act
        var policy = Compile([system], ["system"], systemDeny: [Rule(Read, tags: ["secret"])]);

        // Assert
        Assert.False(policy.CanRead(Member(home.Wifi!, nameof(Wifi.Password))));
        Assert.True(policy.CanRead(Member(home.Wifi!, nameof(Wifi.Ssid))));
    }

    [Fact]
    public void WhenASystemDenyRuleHasAnInvalidPath_ThenCompileThrowsNamingTheSystemRules()
    {
        // Act
        var exception = Assert.Throws<AuthorizationException>(
            () => Compile([Role("Reader")], ["Reader"], systemDeny: [Rule(Read, paths: ["Wifi[0]"])]));

        // Assert
        Assert.StartsWith("Path pattern 'Wifi[0]' of the system rules matches no member", exception.Message);
    }

    [Fact]
    public void WhenActionIsNotKnownToThePolicy_ThenIsAllowedThrows()
    {
        // Arrange
        var home = Create();
        var policy = Compile(Role("Reader", allow: [Rule(Read)]));

        // Act & Assert
        Assert.Throws<ArgumentException>(() => policy.IsAllowed(Member(home.Wifi!, nameof(Wifi.Ssid)), new PermissionAction("subscribe")));
    }

    [Fact]
    public void WhenKnownActionsOmitReadAndWrite_ThenTheyAreKnownAnyway()
    {
        // Arrange
        var home = Create();
        var role = Role("Reader", allow: [Rule(Read)]);

        // Act
        var policy = AuthorizationDefinition.Create([role], [], [Execute], Policies.SlashPaths, new Models.Home(), TestTags.Default).Compile(["Reader"]);
        var canReadSsid = policy.CanRead(Member(home.Wifi!, nameof(Wifi.Ssid)));

        // Assert
        Assert.True(canReadSsid);
    }

    [Fact]
    public void WhenExactly64ActionsAreKnown_ThenTheLastActionIsUsable()
    {
        // Arrange
        var home = Create();
        var member = Member(home.Wifi!, nameof(Wifi.Ssid));
        var actions = Enumerable.Range(1, 62).Select(i => new PermissionAction($"action{i}")).ToArray();
        var role = Role("Operator", allow: [Rule([actions[61]])]);

        // Act
        var policy = AuthorizationDefinition.Create([role], [], actions, Policies.SlashPaths, new Models.Home(), TestTags.Default).Compile(["Operator"]);
        var isAllowedAction61 = policy.IsAllowed(member, actions[61]);
        var isAllowedAction60 = policy.IsAllowed(member, actions[60]);

        // Assert
        Assert.True(isAllowedAction61);
        Assert.False(isAllowedAction60);
    }

    [Fact]
    public void When65ActionsAreKnown_ThenCompileThrows()
    {
        // Arrange
        var actions = Enumerable.Range(1, 63).Select(i => new PermissionAction($"action{i}")).ToArray();

        // Act & Assert
        var exception = Assert.Throws<AuthorizationException>(
            () => AuthorizationDefinition.Create([], [], actions, Policies.SlashPaths, new Models.Home(), TestTags.Default));
        Assert.Equal("At most 64 actions are supported.", exception.Message);
    }

    [Fact]
    public void WhenTheTagProviderReturnsADefaultArray_ThenEvaluationThrowsNamingTheProvider()
    {
        // Arrange
        var home = Create();
        var provider = new DelegateTagProvider(_ => default, ["state"]);
        var policy = Policies.Compile([Role("Reader", allow: [Rule(Read, tags: ["state"])])], ["Reader"], [], provider);

        // Act & Assert
        var exception = Assert.Throws<InvalidOperationException>(() => policy.CanRead(Member(home.Wifi!, nameof(Wifi.Ssid))));
        Assert.Contains(typeof(DelegateTagProvider).FullName!, exception.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhenTheTagProviderThrowsAfterPathsWereBuilt_ThenTheNextEvaluationAllocatesNothing(bool explain)
    {
        // Arrange: the allow rule builds the member's paths, then the deny rule asks the tag provider
        var home = Create();
        var member = Member(home.Wifi!, nameof(Wifi.Ssid));
        var throws = false;
        ImmutableArray<string> tags = ["state"];
        var provider = new DelegateTagProvider(_ => throws ? throw new InvalidOperationException("tags") : tags, ["state", "secret"]);
        var policy = Policies.Compile(
            [Role("Reader", allow: [Rule(Read, paths: ["*/**"])], deny: [Rule(Read, tags: ["secret"])])], ["Reader"], [], provider, root: home);
        Assert.True(policy.CanRead(member));

        // Act
        var canRead = false;
        // Rounds as in AllocationTestHelpers, but each one needs the exception again, as only the evaluation after it is measured.
        var allocated = long.MaxValue;
        for (var round = 0; round < 3 && allocated > 0; round++)
        {
            throws = true;
            Assert.Throws<InvalidOperationException>(() => explain ? policy.Explain(member, PermissionAction.Read).IsAllowed : policy.CanRead(member));
            throws = false;

            var before = GC.GetAllocatedBytesForCurrentThread();
            canRead = policy.CanRead(member);
            allocated = Math.Min(allocated, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        // Assert
        Assert.True(canRead);
        Assert.Equal(0, allocated);
    }

    [Fact]
    public void WhenAMemberBelowASubjectWithTwoParentsIsEvaluatedAgain_ThenNothingIsAllocated()
    {
        // Arrange: the kitchen is held by Home.Rooms and by the bedroom's Neighbor, and the deny with paths needs the
        // paths of both, so the search for several parents runs.
        var home = CreateWithNeighborFirst();
        var member = Member(home.Rooms["Kitchen"].Lights["Ceiling"], nameof(Light.IsOn));
        var policy = Compile(home, Role("Writer", allow: [Rule(Write)], deny: [Rule(Write, paths: ["Rooms[Garage]/**"])]));
        Assert.True(policy.CanWrite(member));

        // Act
        var canWrite = false;
        var allocated = AllocationTestHelpers.MeasureAllocatedBytes(() => canWrite = policy.CanWrite(member));

        // Assert
        Assert.True(canWrite);
        Assert.Equal(0, allocated);
    }

    [Fact]
    public void WhenPolicyIsDenyAll_ThenEverythingIsDeniedForAnyAction()
    {
        // Arrange
        var home = Create();
        var member = Member(home.Wifi!, nameof(Wifi.Ssid));

        // Act
        var canReadMember = AuthorizationPolicy.DenyAll.CanRead(member);
        var isAnythingAllowed = AuthorizationPolicy.DenyAll.IsAllowed(member, new PermissionAction("anything"));
        var canReadSubject = AuthorizationPolicy.DenyAll.IsReadable(Registered(home));

        // Assert
        Assert.False(canReadMember);
        Assert.False(isAnythingAllowed);
        Assert.False(canReadSubject);
    }

    [Fact]
    public void WhenAnIncludedRoleAndTheIncludingRoleBothAllow_ThenExplainNamesTheIncludedRole()
    {
        // Arrange
        var reader = Role("Reader", allow: [Rule(Read)]);
        var agent = Role("Agent", allow: [Rule(Read)], includes: ["Reader"]);
        var policy = Compile([agent, reader], ["Agent"], systemDeny: []);

        // Act
        var decision = policy.Explain(Member(Create().Wifi!, nameof(Wifi.Ssid)), PermissionAction.Read);

        // Assert
        Assert.Equal("Reader", decision.AllowedBy?.Name);
    }
}
