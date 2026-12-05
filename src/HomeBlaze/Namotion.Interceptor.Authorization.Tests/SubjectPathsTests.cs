using Namotion.Interceptor.Authorization.Internal;
using Namotion.Interceptor.Authorization.Tests.Models;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Registry.Paths;
using static Namotion.Interceptor.Authorization.Tests.TestGraph;

namespace Namotion.Interceptor.Authorization.Tests;

public class SubjectPathsTests
{
    private const int MaxPaths = 64;

    [Fact]
    public void WhenSubjectHasASingleChainOfParents_ThenItsPathIsWritten()
    {
        // Arrange
        var context = CreateContext();
        var grandfather = new Person(context);
        var root = new Person(context) { Father = new Person(context) { Father = grandfather } };

        // Act
        var complete = TryGetPaths(root, Registered(grandfather), DefaultPathProvider.Instance, MaxPaths, out var paths);

        // Assert
        Assert.True(complete);
        Assert.Equal([[new PathLink("Father", null), new PathLink("Father", null)]], paths);
    }

    [Fact]
    public void WhenSubjectHasTwoParents_ThenBothPathsAreWrittenInParentOrder()
    {
        // Arrange
        var context = CreateContext();
        var shared = new Person(context);
        var root = new Person(context) { Father = shared };
        root.Children = [shared];

        // Act
        var complete = TryGetPaths(root, Registered(shared), DefaultPathProvider.Instance, MaxPaths, out var paths);

        // Assert
        Assert.True(complete);
        Assert.Equal([[new PathLink("Father", null)], [new PathLink("Children", "0")]], paths);
    }

    [Fact]
    public void WhenAnAncestorAboveTheParentHasTwoParents_ThenAPathPerBranchIsWritten()
    {
        // Arrange
        var context = CreateContext();
        var leaf = new Person(context);
        var middle = new Person(context) { Father = leaf };
        var root = new Person(context);
        root.Mother = middle;
        root.Children = [middle];

        // Act
        var complete = TryGetPaths(root, Registered(leaf), DefaultPathProvider.Instance, MaxPaths, out var paths);

        // Assert
        Assert.True(complete);
        Assert.Equal(
            [
                [new PathLink("Mother", null), new PathLink("Father", null)],
                [new PathLink("Children", "0"), new PathLink("Father", null)]
            ],
            paths);
    }

    [Fact]
    public void WhenSubjectIsTheConfiguredRoot_ThenNoPathIsWrittenAndTheSetIsComplete()
    {
        // Arrange
        var root = new Person(CreateContext());

        // Act
        var complete = TryGetPaths(root, Registered(root), DefaultPathProvider.Instance, MaxPaths, out var paths);

        // Assert
        Assert.True(complete);
        Assert.Empty(paths);
    }

    [Fact]
    public void WhenAPropertyAboveTheParentIsExcluded_ThenTheOtherPathsAreWrittenAndTheSetIsIncomplete()
    {
        // Arrange
        var context = CreateContext();
        var leaf = new Person(context);
        var middle = new Person(context) { Father = leaf };
        var root = new Person(context);
        root.Mother = middle;
        root.Children = [middle];

        // Act
        var complete = TryGetPaths(root, Registered(leaf), new ExcludingPathProvider(nameof(Person.Mother)), MaxPaths, out var paths);

        // Assert
        Assert.False(complete);
        Assert.Equal([[new PathLink("Children", "0"), new PathLink("Father", null)]], paths);
    }

    [Fact]
    public void WhenParentsFormACycle_ThenOnlyTheFinitePathsAreWritten()
    {
        // Arrange
        var context = CreateContext();
        var first = new Person(context);
        var second = new Person(context) { Father = first };
        first.Father = second;
        var root = new Person(context) { Mother = first };

        // Act
        var complete = TryGetPaths(root, Registered(first), DefaultPathProvider.Instance, MaxPaths, out var paths);

        // Assert
        Assert.True(complete);
        Assert.Equal([[new PathLink("Mother", null)]], paths);
    }

    [Fact]
    public void WhenMoreChainsExistThanMaxPaths_ThenMaxPathsAreWrittenAndTheSetIsIncomplete()
    {
        // Arrange
        var context = CreateContext();
        var shared = new Person(context);
        var root = new Person(context) { Father = shared, Mother = shared };
        root.Children = [shared];

        // Act
        var complete = TryGetPaths(root, Registered(shared), DefaultPathProvider.Instance, maxPaths: 2, out var paths);

        // Assert
        Assert.False(complete);
        Assert.Equal([[new PathLink("Father", null)], [new PathLink("Mother", null)]], paths);
    }

    [Fact]
    public void WhenExactlyMaxPathsChainsExist_ThenAllAreWrittenAndTheSetIsComplete()
    {
        // Arrange
        var context = CreateContext();
        var shared = new Person(context);
        var root = new Person(context) { Father = shared, Mother = shared };
        root.Children = [shared];

        // Act
        var complete = TryGetPaths(root, Registered(shared), DefaultPathProvider.Instance, maxPaths: 3, out var paths);

        // Assert
        Assert.True(complete);
        Assert.Equal([[new PathLink("Father", null)], [new PathLink("Mother", null)], [new PathLink("Children", "0")]], paths);
    }

    [Fact]
    public void WhenParentsFormADenseComponentWithoutRoot_ThenTheSearchStopsAtItsBudget()
    {
        // Arrange
        var context = CreateContext();
        var root = new TestItem(context);
        var items = Enumerable.Range(0, 8).Select(_ => new TestItem(context) { Value = "v" }).ToArray();
        for (var i = 0; i < items.Length; i++)
        {
            var current = items[i];
            items[i].Children = items
                .Where(item => item != current)
                .Select((item, index) => (item, index))
                .ToDictionary(entry => entry.index.ToString(), entry => entry.item);
        }

        // Act
        var complete = TryGetPaths(root, Registered(items[0]), DefaultPathProvider.Instance, MaxPaths, out var paths);

        // Assert
        Assert.False(complete);
        Assert.Empty(paths);
    }

    [Fact]
    public void WhenAnInlinePathsKeyResolvesBare_ThenItsLinkHasBothSpellings()
    {
        // Arrange
        var context = CreateContext();
        var light = new TestInlineContainer(context) { Name = "light" };
        var kitchen = new TestInlineContainer(context)
        {
            Name = "kitchen",
            Children = new Dictionary<string, TestInlineContainer> { ["Light"] = light }
        };
        var root = new TestInlineContainer(context)
        {
            Name = "root",
            Children = new Dictionary<string, TestInlineContainer> { ["Kitchen"] = kitchen }
        };

        // Act
        var complete = TryGetPaths(root, Registered(light), DefaultPathProvider.Instance, MaxPaths, out var paths);

        // Assert
        Assert.True(complete);
        Assert.Equal([[new PathLink("Children", "Kitchen", "Kitchen", "Children", "Kitchen"), new PathLink("Children", "Light", "Light", "Children", "Light")]], paths);
    }

    [Fact]
    public void WhenAnInlinePathsKeyIsShadowedByAProperty_ThenItsLinkHasOnlyTheExplicitSpelling()
    {
        // Arrange
        var context = CreateContext();
        var child = new TestInlineContainer(context) { Name = "child" };
        var root = new TestInlineContainer(context)
        {
            Name = "root",
            Children = new Dictionary<string, TestInlineContainer> { ["Name"] = child }
        };

        // Act
        var complete = TryGetPaths(root, Registered(child), DefaultPathProvider.Instance, MaxPaths, out var paths);

        // Assert
        Assert.True(complete);
        Assert.Equal([[new PathLink("Children", "Name", null, "Children", "Name")]], paths);
    }

    [Fact]
    public void WhenAnInlinePathsKeyIsShadowed_ThenTheOtherPathsAreWrittenAndTheSetIsIncomplete()
    {
        // Arrange
        var context = CreateContext();
        var pathProvider = new AttributeBasedPathProvider("test");
        var child = new TestShadowedInlineContainer(context) { Name = "child", Label = "label" };
        var middle = new TestShadowedInlineContainer(context)
        {
            Name = "middle",
            Label = "label",
            Children = new Dictionary<string, TestShadowedInlineContainer> { ["a.b"] = child }
        };
        var root = new TestShadowedInlineContainer(context)
        {
            Name = "root",
            Label = "label",
            Children = new Dictionary<string, TestShadowedInlineContainer> { ["CNC01"] = child, ["Middle"] = middle }
        };

        // Act
        var complete = TryGetPaths(root, Registered(child), pathProvider, MaxPaths, out var paths);

        // Assert
        Assert.False(complete);
        Assert.Equal([[new PathLink(null, "CNC01", "CNC01", "Children", "CNC01")]], paths);
    }

    // The cross-checks below guard the link rules against drift from the registry's path reader and writer: every
    // spelling a link offers must resolve to the subject, the spellings it leaves out must not, and the canonical
    // spelling of the first path must be what TryGetPath writes.

    [Fact]
    public void WhenLinksArePlainProperties_ThenTheyMatchTheRegistry()
    {
        // Arrange
        var context = CreateContext();
        var grandfather = new Person(context);
        var root = new Person(context) { Father = new Person(context) { Mother = grandfather } };

        // Act
        var isComplete = TryGetPaths(root, Registered(grandfather), DefaultPathProvider.Instance, MaxPaths, out var paths);

        // Assert
        AssertLinksMatchRegistry(root, grandfather, DefaultPathProvider.Instance, isComplete, paths, [[new PathLink("Father", null), new PathLink("Mother", null)]]);
    }

    [Fact]
    public void WhenLinkIsADictionaryEntry_ThenItMatchesTheRegistry()
    {
        // Arrange
        var context = CreateContext();
        var child = new TestItem(context);
        var root = new TestItem(context) { Children = new Dictionary<string, TestItem> { ["Entry"] = child } };

        // Act
        var isComplete = TryGetPaths(root, Registered(child), DefaultPathProvider.Instance, MaxPaths, out var paths);

        // Assert
        AssertLinksMatchRegistry(root, child, DefaultPathProvider.Instance, isComplete, paths, [[new PathLink("Children", "Entry")]], unofferedSpellings: ["Entry"]);
    }

    [Fact]
    public void WhenLinkIsACollectionPosition_ThenItMatchesTheRegistry()
    {
        // Arrange
        var context = CreateContext();
        var child = new Person(context);
        var root = new Person(context) { Children = [new Person(context), child] };

        // Act
        var isComplete = TryGetPaths(root, Registered(child), DefaultPathProvider.Instance, MaxPaths, out var paths);

        // Assert
        AssertLinksMatchRegistry(root, child, DefaultPathProvider.Instance, isComplete, paths, [[new PathLink("Children", "1")]], unofferedSpellings: ["1"]);
    }

    [Fact]
    public void WhenLinksAreBareInlinePathsKeys_ThenEveryCombinationOfSpellingsMatchesTheRegistry()
    {
        // Arrange
        var context = CreateContext();
        var light = new TestInlineContainer(context);
        var root = new TestInlineContainer(context)
        {
            Children = new Dictionary<string, TestInlineContainer>
            {
                ["Kitchen"] = new TestInlineContainer(context) { Children = new Dictionary<string, TestInlineContainer> { ["Light"] = light } }
            }
        };

        // Act
        var isComplete = TryGetPaths(root, Registered(light), DefaultPathProvider.Instance, MaxPaths, out var paths);

        // Assert
        AssertLinksMatchRegistry(root, light, DefaultPathProvider.Instance, isComplete, paths, [[new PathLink("Children", "Kitchen", "Kitchen", "Children", "Kitchen"), new PathLink("Children", "Light", "Light", "Children", "Light")]]);
    }

    [Fact]
    public void WhenAnInlinePathsKeyIsShadowedByAProperty_ThenItsExplicitSpellingMatchesTheRegistry()
    {
        // Arrange
        var context = CreateContext();
        var child = new TestInlineContainer(context);
        var root = new TestInlineContainer(context) { Children = new Dictionary<string, TestInlineContainer> { ["Name"] = child } };

        // Act
        var isComplete = TryGetPaths(root, Registered(child), DefaultPathProvider.Instance, MaxPaths, out var paths);

        // Assert
        AssertLinksMatchRegistry(root, child, DefaultPathProvider.Instance, isComplete, paths, [[new PathLink("Children", "Name", null, "Children", "Name")]], unofferedSpellings: ["Name"]);
    }

    [Theory]
    [InlineData("a]b", true)]
    [InlineData("'q", true)]
    [InlineData("x y", true)]
    [InlineData("", false)]
    [InlineData("a.b", false)]
    [InlineData("a[b", false)]
    [InlineData("Children", false)]
    public void WhenAnInlinePathsKeyNeedsQuotingHasSyntaxCharactersOrIsTheOwnSegment_ThenItsSpellingsMatchTheRegistry(string key, bool isReadBare)
    {
        // Arrange
        var context = CreateContext();
        var child = new TestInlineContainer(context);
        var root = new TestInlineContainer(context) { Children = new Dictionary<string, TestInlineContainer> { [key] = child } };
        string[] unofferedSpellings = isReadBare || key.Length == 0 ? [] : [key];

        // Act
        var isComplete = TryGetPaths(root, Registered(child), DefaultPathProvider.Instance, MaxPaths, out var paths);

        // Assert
        AssertLinksMatchRegistry(root, child, DefaultPathProvider.Instance, isComplete, paths, [[new PathLink("Children", key, isReadBare ? key : null, "Children", isReadBare ? key : null)]], unofferedSpellings);
    }

    [Fact]
    public void WhenTheExplicitFormOfAnInlinePathsKeyIsShadowed_ThenOnlyItsBareSpellingMatchesTheRegistry()
    {
        // Arrange
        var context = CreateContext();
        var child = new TestShadowedInlineContainer(context);
        var root = new TestShadowedInlineContainer(context)
        {
            Children = new Dictionary<string, TestShadowedInlineContainer> { ["CNC01"] = child }
        };
        var pathProvider = new AttributeBasedPathProvider("test");

        // Act
        var isComplete = TryGetPaths(root, Registered(child), pathProvider, MaxPaths, out var paths);

        // Assert
        AssertLinksMatchRegistry(root, child, pathProvider, isComplete, paths, [[new PathLink(null, "CNC01", "CNC01", "Children", "CNC01")]], unofferedSpellings: ["Children[CNC01]"]);
    }

    [Fact]
    public void WhenAnAttributeShadowsTheBareSpellingOfAnInlinePathsKey_ThenOnlyItsExplicitSpellingMatchesTheRegistry()
    {
        // Arrange
        var home = TestGraph.Create();
        var garage = new Room();
        home.Areas = new Dictionary<string, Room> { ["Garage"] = garage };
        Member(home, nameof(Home.Wifi)).AddAttribute("Garage", typeof(string), _ => "x", null);

        // Act
        var isComplete = TryGetPaths(home, Registered(garage), Policies.SlashPaths, MaxPaths, out var paths);

        // Assert
        AssertLinksMatchRegistry(home, garage, Policies.SlashPaths, isComplete, paths, [[new PathLink("Areas", "Garage", null, "Areas", "Garage")]], unofferedSpellings: ["Garage"]);
    }

    [Fact]
    public void WhenAnAttributeShadowsTheOwnSegmentOfAnInlinePathsProperty_ThenOnlyTheBareSpellingOfItsKeyMatchesTheRegistry()
    {
        // Arrange
        var home = TestGraph.Create();
        var garage = new Room();
        home.Areas = new Dictionary<string, Room> { ["Garage"] = garage };
        Member(home, nameof(Home.Wifi)).AddAttribute("Areas", typeof(string), _ => "x", null);

        // Act
        var isComplete = TryGetPaths(home, Registered(garage), Policies.SlashPaths, MaxPaths, out var paths);

        // Assert
        AssertLinksMatchRegistry(home, garage, Policies.SlashPaths, isComplete, paths, [[new PathLink(null, "Garage", "Garage", "Areas", "Garage")]], unofferedSpellings: ["Areas[Garage]"]);
    }

    [Fact]
    public void WhenAPathMixesLinkShapes_ThenEveryCombinationOfSpellingsMatchesTheRegistry()
    {
        // Arrange
        var home = new Home(CreateContext());
        var lamp = new Light();
        var bedroom = new Room { Lights = new Dictionary<string, Light> { ["Lamp"] = lamp } };
        home.Areas = new Dictionary<string, Room> { ["Kitchen"] = new Room { Neighbor = bedroom } };

        // Act
        var isComplete = TryGetPaths(home, Registered(lamp), Policies.SlashPaths, MaxPaths, out var paths);

        // Assert
        AssertLinksMatchRegistry(home, lamp, Policies.SlashPaths, isComplete, paths, [[new PathLink("Areas", "Kitchen", "Kitchen", "Areas", "Kitchen"), new PathLink("Neighbor", null), new PathLink("Lights", "Lamp")]]);
    }

    [Fact]
    public void WhenLinkIsASubjectHoldingAttribute_ThenItMatchesTheRegistry()
    {
        // Arrange
        var home = TestGraph.Create();
        var sensor = home.Rooms["Kitchen"].Sensor!;
        var probe = new Light();
        sensor.Temperature_Probe = probe;

        // Act
        var isComplete = TryGetPaths(home, Registered(probe), Policies.SlashPaths, MaxPaths, out var paths);

        // Assert
        AssertLinksMatchRegistry(home, probe, Policies.SlashPaths, isComplete, paths, [[new PathLink("Rooms", "Kitchen"), new PathLink("Sensor", null), new PathLink("Probe", null)]]);
    }

    [Fact]
    public void WhenLinkIsAnAttributeOfAnExcludedProperty_ThenNoPathIsListedAndTheRegistryBuildsAndResolvesNone()
    {
        // Arrange
        const string ProbePath = "Rooms[Kitchen].Sensor.Probe";
        var home = TestGraph.Create();
        var sensor = home.Rooms["Kitchen"].Sensor!;
        var probe = new Light();
        sensor.Temperature_Probe = probe;
        var pathProvider = new ExcludingPathProvider(nameof(Sensor.Temperature));
        var registeredRoot = Registered(home);
        var registeredProbe = Registered(probe);
        var probeParent = registeredProbe.Parents[0];
        var defaultProviderPath = probeParent.Property.TryGetPath(DefaultPathProvider.Instance, rootSubject: null, probeParent.Index);

        // Act
        var complete = TryGetPaths(home, registeredProbe, pathProvider, MaxPaths, out var paths);

        // Assert
        Assert.False(complete);
        Assert.Empty(paths);
        Assert.Null(probeParent.Property.TryGetPath(pathProvider, rootSubject: null, probeParent.Index));
        Assert.Equal(ProbePath, defaultProviderPath);
        Assert.Same(probe, DefaultPathProvider.Instance.TryGetSubjectFromPath(registeredRoot, ProbePath)?.Subject);
        Assert.Null(pathProvider.TryGetSubjectFromPath(registeredRoot, ProbePath));
    }

    [Fact]
    public void WhenTheOwnSegmentOfAnInlinePropertyWithoutAnIndexIsShadowed_ThenNoPathIsListedAndTheRegistryBuildsAndResolvesNone()
    {
        // Arrange
        var light = new Light();
        var root = new TestShadowedInlineReference(CreateContext()) { Label = "label", Child = light };
        var pathProvider = new AttributeBasedPathProvider("test");
        var registeredLight = Registered(light);
        var lightParent = registeredLight.Parents[0];

        // Act
        var complete = TryGetPaths(root, registeredLight, pathProvider, MaxPaths, out var paths);

        // Assert
        Assert.False(complete);
        Assert.Empty(paths);
        Assert.Null(lightParent.Property.TryGetPath(pathProvider, rootSubject: null, lightParent.Index));
        Assert.Null(pathProvider.TryGetSubjectFromPath(Registered(root), "Child"));
    }

    private static bool TryGetPaths(IInterceptorSubject root, RegisteredSubject subject, PathProviderBase pathProvider, int maxPaths, out List<PathLink[]> paths)
    {
        var store = new PathStore();
        var graph = new AuthorizationGraph(root.Context.GetService<ISubjectRegistry>(), root);
        var isComplete = SubjectPaths.TryGetPaths(subject, pathProvider, store, maxPaths, graph, out _);
        paths = Enumerable.Range(0, store.Count).Select(index => store[index].ToArray()).ToList();
        return isComplete;
    }

    private static void AssertLinksMatchRegistry(
        IInterceptorSubject root, IInterceptorSubject subject, PathProviderBase pathProvider, bool isComplete, List<PathLink[]> paths,
        PathLink[][] expectedPaths, string[]? unofferedSpellings = null)
    {
        var registeredRoot = Registered(root);
        var registeredSubject = Registered(subject);

        Assert.True(isComplete);
        Assert.Equal(expectedPaths, paths);

        // A deny matches every spelling an allow matches.
        foreach (var link in paths.SelectMany(path => path))
        {
            Assert.Equal(link.Segment ?? link.StructuralSegment, link.StructuralSegment);
            Assert.Equal(link.BareKey ?? link.StructuralBareKey, link.StructuralBareKey);
        }

        foreach (var spelling in paths.SelectMany(path => GetSpellings(path, pathProvider)))
        {
            Assert.Same(subject, pathProvider.TryGetSubjectFromPath(registeredRoot, spelling)?.Subject);
        }

        foreach (var spelling in unofferedSpellings ?? [])
        {
            Assert.NotSame(subject, pathProvider.TryGetSubjectFromPath(registeredRoot, spelling)?.Subject);
        }

        var firstParent = registeredSubject.Parents[0];
        Assert.Equal(firstParent.Property.TryGetPath(pathProvider, rootSubject: null, firstParent.Index), GetCanonicalSpelling(paths[0], pathProvider));
    }

    // Every combination of the spellings of the links.
    private static List<string> GetSpellings(PathLink[] path, PathProviderBase pathProvider)
    {
        List<string> spellings = [""];
        foreach (var link in path)
        {
            var linkSpellings = GetLinkSpellings(link, pathProvider);
            spellings = spellings
                .SelectMany(prefix => linkSpellings.Select(spelling => prefix.Length == 0 ? spelling : prefix + pathProvider.PathSeparator + spelling))
                .ToList();
        }

        return spellings;
    }

    private static List<string> GetLinkSpellings(PathLink link, PathProviderBase pathProvider)
    {
        var spellings = new List<string>();
        if (link.BareKey is not null)
        {
            spellings.Add(link.BareKey);
        }

        if (link.Segment is not null)
        {
            spellings.Add(GetExplicitSpelling(link, pathProvider));
        }

        return spellings;
    }

    private static string GetCanonicalSpelling(PathLink[] path, PathProviderBase pathProvider)
        => string.Join(pathProvider.PathSeparator, path.Select(link => link.BareKey ?? GetExplicitSpelling(link, pathProvider)));

    private static string GetExplicitSpelling(PathLink link, PathProviderBase pathProvider)
        => link.Index is null ? link.Segment! : $"{link.Segment}{pathProvider.IndexOpen}{Quote(link.Index, pathProvider)}{pathProvider.IndexClose}";

    // The registry's writer quotes a key that is empty, starts with a quote or contains the index close character,
    // doubling the quotes inside.
    private static string Quote(string index, PathProviderBase pathProvider)
        => index.Length == 0 || index[0] == '\'' || index.Contains(pathProvider.IndexClose)
            ? $"'{index.Replace("'", "''")}'"
            : index;
}
