using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;
using Namotion.Interceptor.Authorization.Internal;
using Namotion.Interceptor.Authorization.Internal.Paths;
using Namotion.Interceptor.Authorization.Tests.Models;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Registry.Paths;
using static Namotion.Interceptor.Authorization.Tests.TestGraph;

namespace Namotion.Interceptor.Authorization.Tests.Paths;

/// <summary>
/// Checks that <c>**</c> alone and <c>**</c> followed by one segment without an index, which compile to a glob over the
/// member's segment, decide every member of a subject whose paths can all be listed as matching the pattern against the
/// member's paths would. Two oracles take the place of the segment glob: the same pattern spelled as two patterns
/// that depend on the location and together match the same member paths, which the policy matches against the listed
/// paths, and the member's segment, which ends every member path, matched by a glob written here.
/// </summary>
public class SegmentGlobDifferentialTests
{
    private static readonly string[] Globs =
    [
        "*", "IsOn", "Is*", "*On", "*n*", "Brightness", "Unit", "Source", "Probe", "Backup", "Extra", "Garden", "Kitchen",
        "Lamp", "Lights", "Light*", "Rooms", "Areas", "Wifi", "TurnOn", "Set*", "Name", "Children", "Label", "Child",
        "Father", "Mo*", "Power", "Level", "Lamps", "Zones", "unit", "Pass*", "Word", "Turn.On", "a", "b", "*b", "a*"
    ];

    private static readonly string[] AddedNames = ["TurnOn", "SetLevel", "Garden", "Kitchen", "Unit", "Lights", "Children"];

    public static TheoryData<string> ScenarioNames => [.. Scenarios.Keys];

    private static Dictionary<string, Func<Scenario>> Scenarios { get; } = new()
    {
        ["home, default provider"] = () => new Scenario(CreateHome(), DefaultPathProvider.Instance),
        ["home, slash provider"] = () => new Scenario(CreateHome(), Policies.SlashPaths),
        ["home, Sensor excluded"] = () => new Scenario(CreateHome(), new ExcludingPathProvider(nameof(Room.Sensor), '/')),
        ["home, Temperature excluded"] = () => new Scenario(CreateHome(), new ExcludingPathProvider(nameof(Sensor.Temperature))),
        ["home, Areas excluded"] = () => new Scenario(CreateHome(), new ExcludingPathProvider(nameof(Home.Areas), '/')),
        ["home, renaming provider"] = () => new Scenario(CreateHome(), new RenamingPathProvider()),
        ["inline container, default provider"] = () => new Scenario(CreateInlineContainer(), DefaultPathProvider.Instance),
        ["inline container, Name excluded"] = () => new Scenario(CreateInlineContainer(), new ExcludingPathProvider(nameof(TestInlineContainer.Name), '/')),
        ["shadowed inline container, attribute provider"] = () => new Scenario(CreateShadowedInlineContainer(), new AttributeBasedPathProvider("test")),
        ["shadowed inline container, default provider"] = () => new Scenario(CreateShadowedInlineContainer(), Policies.SlashPaths),
        ["shadowed inline reference, attribute provider"] = () => new Scenario(CreateShadowedInlineReference(), new AttributeBasedPathProvider("test", '/')),
        ["persons, default provider"] = () => new Scenario(CreatePersons(), DefaultPathProvider.Instance),
        ["persons, Mother excluded"] = () => new Scenario(CreatePersons(), new ExcludingPathProvider(nameof(Person.Mother)))
    };

    [Theory]
    [MemberData(nameof(ScenarioNames))]
    public void WhenAPatternIsALocationIndependentGlob_ThenEveryListableMemberIsDecidedAsByItsPaths(string scenarioName)
    {
        // Arrange
        var scenario = Scenarios[scenarioName]();
        var members = ListMembers(scenario);
        var patterns = CreatePatterns(scenario.Provider);
        var disagreements = new List<string>();

        // Act
        foreach (var (fast, slow, glob) in patterns)
        {
            var allowFast = Compile(scenario, allow: [Rule(fast)], deny: []);
            var allowSlow = Compile(scenario, allow: [Rule(slow)], deny: []);
            var slowText = string.Join(", ", slow);
            var denyFast = Compile(scenario, allow: [Rule([])], deny: [Rule(fast)]);
            var denySlow = Compile(scenario, allow: [Rule([])], deny: [Rule(slow)]);
            foreach (var member in members)
            {
                var expected = Matches(glob, member.Segment);
                Compare(disagreements, member, fast, "allow fast", allowFast.CanRead(member.Property), expected);
                Compare(disagreements, member, slowText, "allow slow", allowSlow.CanRead(member.Property), expected);
                Compare(disagreements, member, fast, "deny fast", denyFast.CanRead(member.Property), !expected);
                Compare(disagreements, member, slowText, "deny slow", denySlow.CanRead(member.Property), !expected);
                Compare(disagreements, member, fast, "deny fast execute", denyFast.IsAllowed(member.Property, Policies.Execute), !expected);
            }

            foreach (var subject in members.Select(member => member.Property.Parent).Distinct())
            {
                Compare(disagreements, subject, fast, "readable", allowFast.IsReadable(subject), allowSlow.IsReadable(subject));
            }
        }

        // Assert
        Assert.True(members.Count > 0, "No member of the scenario has paths that can all be listed.");
        Assert.True(disagreements.Count == 0, string.Join(Environment.NewLine, disagreements));
    }

    [Theory]
    [MemberData(nameof(ScenarioNames))]
    public void WhenPatternsAreRulesInOrder_ThenExplainNamesTheFirstRuleWhoseGlobMatches(string scenarioName)
    {
        // Arrange
        var scenario = Scenarios[scenarioName]();
        var members = ListMembers(scenario);
        var patterns = CreatePatterns(scenario.Provider);
        var fastRules = patterns.Select(pattern => Rule(pattern.Fast)).ToArray();
        var slowRules = patterns.Select(pattern => Rule(pattern.Slow)).ToArray();

        // The rules in reverse order as well, so that "*" is not always the first rule that matches.
        var policies = new[]
        {
            (Rules: fastRules, Policy: Compile(scenario, allow: fastRules, deny: fastRules)),
            (Rules: slowRules, Policy: Compile(scenario, allow: slowRules, deny: slowRules)),
            (Rules: fastRules.Reverse().ToArray(), Policy: Compile(scenario, allow: [.. fastRules.Reverse()], deny: [.. fastRules.Reverse()])),
            (Rules: slowRules.Reverse().ToArray(), Policy: Compile(scenario, allow: [.. slowRules.Reverse()], deny: [.. slowRules.Reverse()]))
        };
        var disagreements = new List<string>();

        // Act
        foreach (var member in members)
        {
            foreach (var (rules, policy) in policies)
            {
                var decision = policy.Explain(member.Property, PermissionAction.Read);
                var expected = rules.FirstOrDefault(rule => Matches(GetGlob(rule.Paths[0], scenario.Provider), member.Segment));
                if (!ReferenceEquals(decision.AllowedByRule, expected) || !ReferenceEquals(decision.DeniedByRule, expected))
                {
                    disagreements.Add(
                        $"{Describe(member)}: Explain names allow '{decision.AllowedByRule?.Paths[0]}' and deny '{decision.DeniedByRule?.Paths[0]}', expected '{expected?.Paths[0]}'");
                }
            }
        }

        // Assert
        Assert.True(members.Count > 0, "No member of the scenario has paths that can all be listed.");
        Assert.True(disagreements.Count == 0, string.Join(Environment.NewLine, disagreements));
    }

    [Theory]
    [MemberData(nameof(ScenarioNames))]
    public void WhenAMemberIsDescribedAndThenAdded_ThenBothAreDecidedAsByTheirPaths(string scenarioName)
    {
        // Arrange
        var scenario = Scenarios[scenarioName]();
        var subjects = ListMembers(scenario).Select(member => member.Property.Parent).Distinct().ToArray();
        var patterns = CreatePatterns(scenario.Provider);
        var policies = patterns
            .Select(pattern => (
                pattern.Fast,
                pattern.Glob,
                Allow: Compile(scenario, allow: [Rule(pattern.Fast)], deny: []),
                Deny: Compile(scenario, allow: [Rule([])], deny: [Rule(pattern.Fast)])))
            .ToArray();
        var disagreements = new List<string>();

        // Act
        foreach (var subject in subjects)
        {
            foreach (var name in AddedNames)
            {
                DescribeThenAdd(scenario, subject, name, policies, disagreements);
            }
        }

        // Assert
        Assert.True(subjects.Length > 0, "No subject of the scenario has paths that can all be listed.");
        Assert.True(disagreements.Count == 0, string.Join(Environment.NewLine, disagreements));
    }

    private static void DescribeThenAdd(
        Scenario scenario, RegisteredSubject subject, string name,
        (string Fast, string Glob, AuthorizationPolicy Allow, AuthorizationPolicy Deny)[] policies, List<string> disagreements)
    {
        // A name the subject already has is added as an attribute of its first property instead.
        var attributed = subject.Properties.FirstOrDefault(property => !property.IsAttribute);
        var addsAttribute = subject.TryGetProperty(name) is not null;
        if (addsAttribute && (attributed is null || attributed.TryGetAttribute(name) is not null))
        {
            return;
        }

        var segment = scenario.Provider is RenamingPathProvider renaming ? renaming.Rename(name) : name;
        var tags = addsAttribute ? ImmutableArray.Create("attribute") : ImmutableArray.Create("state");
        var description = new MemberDescription(subject, tags, segment);
        var described = policies
            .Select(policy => (Allow: policy.Allow.IsAllowed(description, PermissionAction.Read), Deny: policy.Deny.IsAllowed(description, PermissionAction.Read)))
            .ToArray();

        var added = addsAttribute
            ? attributed!.AddAttribute(name, typeof(string), _ => "x", null)
            : subject.AddProperty(name, typeof(string), _ => "x", null);

        var member = new ListedMember(added, segment);
        for (var i = 0; i < policies.Length; i++)
        {
            var (fast, glob, allow, deny) = policies[i];
            var expected = Matches(glob, segment);
            Compare(disagreements, member, fast, "described allow", described[i].Allow, expected);
            Compare(disagreements, member, fast, "described deny", described[i].Deny, !expected);
            Compare(disagreements, member, fast, "added allow", allow.IsAllowed(added, PermissionAction.Read), expected);
            Compare(disagreements, member, fast, "added deny", deny.IsAllowed(added, PermissionAction.Read), !expected);
        }
    }

    /// <summary>
    /// Every member of every subject reachable from the root whose paths the policy lists completely, with the
    /// member's segment as the oracle reads it.
    /// </summary>
    private static List<ListedMember> ListMembers(Scenario scenario)
    {
        var members = new List<ListedMember>();
        foreach (var subject in ListReachableSubjects(scenario.Root))
        {
            if (!ArePathsComplete(subject, scenario))
            {
                continue;
            }

            foreach (var property in subject.Properties)
            {
                members.Add(new ListedMember(property, GetOracleSegment(property, scenario)));
            }
        }

        return members;
    }

    private static List<RegisteredSubject> ListReachableSubjects(IInterceptorSubject root)
    {
        var subjects = new List<RegisteredSubject> { Registered(root) };
        var seen = new HashSet<RegisteredSubject>(subjects);
        for (var i = 0; i < subjects.Count; i++)
        {
            foreach (var child in subjects[i].Properties.SelectMany(property => property.Children))
            {
                if (seen.Add(Registered(child.Subject)))
                {
                    subjects.Add(Registered(child.Subject));
                }
            }
        }

        return subjects;
    }

    private static bool ArePathsComplete(RegisteredSubject subject, Scenario scenario)
    {
        Assert.True(AuthorizationGraph.TryCreate(subject, scenario.Root, out var graph));
        var state = EvaluationState.Rent();
        try
        {
            return state.BuildPaths(subject, scenario.Provider, Limits.MaxPaths, graph).IsComplete;
        }
        finally
        {
            EvaluationState.Return(state);
        }
    }

    // The provider's segment, or the browse name of a member the provider excludes; the registry's path to the member,
    // when it builds one, ends in it. A segment that contains the separator stays one segment, as the registry keeps it.
    private static string GetOracleSegment(RegisteredSubjectProperty property, Scenario scenario)
    {
        var provider = scenario.Provider;
        var segment = provider.TryGetPropertySegment(property, out var providerSegment) ? providerSegment : property.BrowseName;
        var memberPath = property.TryGetPath(provider, scenario.Root);
        Assert.True(
            memberPath is null || memberPath == segment || memberPath.EndsWith(provider.PathSeparator + segment, StringComparison.Ordinal),
            $"The registry's path '{memberPath}' does not end in the segment '{segment}'.");
        return segment;
    }

    private static (string Fast, string[] Slow, string Glob)[] CreatePatterns(PathProviderBase provider)
        => Globs
            .Where(glob => !glob.Contains(provider.PathSeparator))
            .Select(glob => ToPatterns(glob, provider))
            .ToArray();

    // A glob written independently of the library: * stands for any text, every other character for itself.
    private static bool Matches(string glob, string segment)
        => Regex.IsMatch(segment, "^" + Regex.Escape(glob).Replace("\\*", ".*") + "$", RegexOptions.Singleline | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    // ** is * or *.**, and **.G is G or *.**.G: a member of the root or one below it.
    private static (string Fast, string[] Slow, string Glob) ToPatterns(string glob, PathProviderBase provider)
    {
        var separator = provider.PathSeparator;
        var fast = glob == "*" ? "**" : $"**{separator}{glob}";
        string[] slow = glob == "*" ? ["*", $"*{separator}**"] : [glob, $"*{separator}**{separator}{glob}"];

        // Guards the premise: the first takes the segment glob, the others are matched against the listed paths.
        Assert.NotNull(PathPattern.Parse(fast, provider, "Test").SegmentGlob);
        Assert.All(slow, pattern => Assert.Null(PathPattern.Parse(pattern, provider, "Test").SegmentGlob));
        return (fast, slow, glob);
    }

    private static string GetGlob(string pattern, PathProviderBase provider)
    {
        var last = pattern[(pattern.LastIndexOf(provider.PathSeparator) + 1)..];
        return last == "**" ? "*" : last;
    }

    private static PermissionRule Rule(string pattern)
        => Rule([pattern]);

    private static PermissionRule Rule(string[] patterns)
        => Policies.Rule([PermissionAction.Read, Policies.Execute], patterns.Length == 0 ? null : patterns);

    private static AuthorizationPolicy Compile(Scenario scenario, PermissionRule[] allow, PermissionRule[] deny)
        => AuthorizationDefinition
            .Create([Policies.Role("Role", allow, deny)], [], Policies.KnownActions, scenario.Provider, scenario.Root, TestTags.Default)
            .Compile(["Role"]);

    private static void Compare(List<string> disagreements, ListedMember member, string pattern, string check, bool actual, bool expected)
    {
        if (actual != expected)
        {
            disagreements.Add($"{Describe(member)}, pattern '{pattern}', {check}: expected {expected}, actual {actual}");
        }
    }

    private static void Compare(List<string> disagreements, RegisteredSubject subject, string pattern, string check, bool actual, bool expected)
    {
        if (actual != expected)
        {
            disagreements.Add($"subject {subject.Subject.GetType().Name}, pattern '{pattern}', {check}: segment glob {actual}, listed paths {expected}");
        }
    }

    private static string Describe(ListedMember member)
        => $"member {member.Property.Parent.Subject.GetType().Name}.{member.Property.Name} (oracle segment '{member.Segment}')";

    private static Home CreateHome()
    {
        var home = TestGraph.Create();
        var kitchen = home.Rooms["Kitchen"];
        var bedroom = home.Rooms["Bedroom"];

        // Subjects with several parents.
        bedroom.Neighbor = kitchen;
        home.Spare = kitchen.Lights["Ceiling"];

        // A subject below an attribute, and [InlinePaths] keys that are bare, collide with a property's segment or
        // the property's own segment, or contain path characters.
        kitchen.Sensor!.Temperature_Probe = new Light();
        var garden = new Room { Lights = new Dictionary<string, Light> { ["Lamp"] = new Light() } };
        home.Areas = new Dictionary<string, Room>
        {
            ["Garden"] = garden,
            ["Wifi"] = new Room(),
            ["Areas"] = new Room(),
            ["North.Wing/East"] = new Room()
        };

        // Dynamic properties and attributes, a dynamic attribute of an attribute, and dynamic members that hold a
        // subject, one of them an attribute.
        var wifi = Registered(home.Wifi!);
        wifi.AddProperty("TurnOn", typeof(bool), _ => false, null);
        wifi.AddProperty("SetLevel", typeof(int), _ => 0, null);
        wifi.AddProperty("a.b", typeof(int), _ => 0, null);
        wifi.AddProperty("a/b", typeof(int), _ => 0, null);
        Member(home.Wifi!, nameof(Wifi.Ssid))
            .AddAttribute("Unit", typeof(string), _ => "x", null)
            .AddAttribute("Source", typeof(string), _ => "y", null);
        Registered(garden).AddProperty("Garden", typeof(string), _ => "z", null);
        Registered(bedroom).AddProperty("Kitchen", typeof(string), _ => "z", null);

        Light? extra = null;
        Registered(home)
            .AddProperty("Extra", typeof(Light), _ => extra, (_, value) => extra = (Light?)value)
            .SetValue(new Light());

        Light? backup = null;
        Member(home, nameof(Home.Wifi))
            .AddAttribute("Backup", typeof(Light), _ => backup, (_, value) => backup = (Light?)value)
            .SetValue(new Light());

        return home;
    }

    private static TestInlineContainer CreateInlineContainer()
    {
        var context = CreateContext();
        var light = new TestInlineContainer(context) { Name = "light" };
        var kitchen = new TestInlineContainer(context)
        {
            Name = "kitchen",
            Children = new Dictionary<string, TestInlineContainer> { ["Light"] = light, ["Name"] = new(context) }
        };

        return new TestInlineContainer(context)
        {
            Name = "root",
            Children = new Dictionary<string, TestInlineContainer>
            {
                ["Kitchen"] = kitchen,
                ["Children"] = new(context),
                ["Lamp"] = light
            }
        };
    }

    private static TestShadowedInlineContainer CreateShadowedInlineContainer()
    {
        var context = CreateContext();
        var child = new TestShadowedInlineContainer(context) { Name = "child" };
        return new TestShadowedInlineContainer(context)
        {
            Label = "root",
            Children = new Dictionary<string, TestShadowedInlineContainer> { ["Kitchen"] = child, ["name"] = new(context) }
        };
    }

    private static TestShadowedInlineReference CreateShadowedInlineReference()
    {
        var context = CreateContext();
        return new TestShadowedInlineReference(context) { Label = "root", Child = new Light() };
    }

    private static Person CreatePersons()
    {
        var context = CreateContext();
        var father = new Person(context);
        var mother = new Person(context);
        var child = new Person(context) { Father = father, Mother = mother };

        // Father and child hold each other, and every subject below the root has several parents.
        father.Children = [child];
        mother.Children = [child];
        return new Person(context) { Father = father, Mother = mother, Children = [child, father] };
    }

    private sealed record Scenario(IInterceptorSubject Root, PathProviderBase Provider);

    private readonly record struct ListedMember(RegisteredSubjectProperty Property, string Segment);

    /// <summary>Gives some properties a segment other than their name, some of them with path characters in it.</summary>
    private sealed class RenamingPathProvider : PathProviderBase
    {
        private static readonly Dictionary<string, string> Segments = new()
        {
            [nameof(Light.IsOn)] = "Power",
            [nameof(Light.Brightness)] = "Level",
            [nameof(Room.Lights)] = "Lamps",
            [nameof(Room.Sensor)] = "Probe",
            ["Unit"] = "unit",
            [nameof(Home.Areas)] = "Zones",
            ["TurnOn"] = "Turn.On",
            [nameof(Wifi.Password)] = "Pass/Word"
        };

        public override char PathSeparator => '/';

        public string Rename(string name) => Segments.GetValueOrDefault(name, name);

        public override bool TryGetPropertySegment(RegisteredSubjectProperty property, [NotNullWhen(true)] out string? segment)
        {
            segment = Rename(property.BrowseName);
            return true;
        }
    }
}
