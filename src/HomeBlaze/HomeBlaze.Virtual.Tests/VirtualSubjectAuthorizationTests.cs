using System.Collections.Concurrent;
using System.Reactive.Concurrency;
using HomeBlaze.Abstractions;
using HomeBlaze.Authorization;
using HomeBlaze.Virtual.Model;
using HomeBlaze.Virtual.Runtime;
using HomeBlaze.Virtual.Tests.Testing;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Derived;
using static HomeBlaze.Virtual.Tests.Testing.TestHttpPolling;

namespace HomeBlaze.Virtual.Tests;

public class VirtualSubjectAuthorizationTests
{
    private const string Email = "alice@example.com";

    private static void AddSolar(VirtualTestGraph graph, string name, VirtualProperty property)
    {
        var solar = graph.CreateVirtualSubject(new Dictionary<string, VirtualProperty> { [name] = property });
        graph.Add("Solar", solar);
    }

    private static void AddAlice(VirtualTestGraph graph)
    {
        var alice = new User();
        graph.Add("Alice", alice);
        alice.TryGetRegisteredSubject()!.TryGetProperty(nameof(User.Email))!.SetValue(Email);
    }

    private static object? Read(VirtualTestGraph graph, string path) =>
        VirtualExpression.ResolveProperty(graph.Resolver, path, graph.Root, graph.Permissions)?.GetValue();

    private static RegisteredSubjectProperty GetVirtualProperty(VirtualTestGraph graph, string name) =>
        graph.Root.Children["Solar"].TryGetRegisteredSubject()!.TryGetProperty(name)!;

    [Fact]
    public void WhenExpressionReadsEmailOfUser_ThenValueIsMissing()
    {
        // Arrange
        var graph = new VirtualTestGraph();
        AddAlice(graph);

        // Act
        AddSolar(graph, "Mail", new VirtualProperty { Expression = "/Alice/Email", DataType = VirtualDataType.Text });

        // Assert
        Assert.Equal(ServiceStatus.Running, Assert.IsType<VirtualSubject>(graph.Root.Children["Solar"]).Status);
        Assert.Null(GetVirtualProperty(graph, "Mail").GetValue());
        Assert.Null(Read(graph, "/Alice/Email"));
        Assert.Equal(Email, graph.Root.Children["Alice"].TryGetRegisteredSubject()!.TryGetProperty(nameof(User.Email))!.GetValue());
    }

    [Fact]
    public void WhenBindingReadsEmailOfUser_ThenValueIsNull()
    {
        // Arrange
        var graph = new VirtualTestGraph();
        AddAlice(graph);

        // Act
        AddSolar(graph, "Mail", new VirtualProperty { Path = "/Alice/Email", DataType = VirtualDataType.Text });

        // Assert
        Assert.Null(GetVirtualProperty(graph, "Mail").GetValue());
    }

    [Fact]
    public void WhenBindingWritesMemberTheReaderMayNotRead_ThenWriteThrows()
    {
        // Arrange
        var graph = new VirtualTestGraph();
        var agent = new TestAgent();
        graph.Add("Agent", agent);
        AddSolar(graph, "Note", new VirtualProperty { Path = "/Agent/Note", DataType = VirtualDataType.Text });

        // Act
        var exception = Assert.Throws<InvalidOperationException>(() => GetVirtualProperty(graph, "Note").SetValue("changed"));

        // Assert
        Assert.Contains("leads to no readable property", exception.Message);
        Assert.Equal("private", agent.Note);
    }

    [Fact]
    public void WhenBindingWritesHiddenSubject_ThenWriteThrows()
    {
        // Arrange
        var graph = new VirtualTestGraph();
        var hidden = new TestHiddenSubject { Value = 3m };
        graph.Add("Hidden", hidden);
        AddSolar(graph, "Mirror", new VirtualProperty { Path = "/Hidden/Value", DataType = VirtualDataType.Number });

        // Act & Assert
        Assert.Equal(3m, GetVirtualProperty(graph, "Mirror").GetValue());
        var exception = Assert.Throws<InvalidOperationException>(() => GetVirtualProperty(graph, "Mirror").SetValue(5m));
        Assert.Contains("belongs to access control", exception.Message);
        Assert.Equal(3m, hidden.Value);
    }

    [Fact]
    public void WhenMemberBelongsToHiddenSubject_ThenItCannotBeBound()
    {
        // Arrange
        var graph = new VirtualTestGraph();
        var hidden = new TestHiddenSubject();
        graph.Add("Hidden", hidden);

        // Act
        var canBind = VirtualExpression.CanBind(hidden.TryGetRegisteredSubject()!.TryGetProperty(nameof(TestHiddenSubject.Value))!);

        // Assert
        Assert.False(canBind);
    }

    [Fact]
    public void WhenBindingWritesOrdinaryTarget_ThenTargetIsWritten()
    {
        // Arrange
        var graph = new VirtualTestGraph();
        var meter = new TestMeter { Power = 1 };
        graph.Add("Meter", meter);
        AddSolar(graph, "Mirror", new VirtualProperty { Path = "/Meter/Power", DataType = VirtualDataType.Number });

        // Act
        GetVirtualProperty(graph, "Mirror").SetValue(7m);

        // Assert
        Assert.Equal(7m, meter.Power);
    }

    private static void AddHttpSubject(VirtualTestGraph graph)
    {
        AddAlice(graph);
        graph.Add("Agent", new TestAgent());
        graph.Add("Hidden", new TestHiddenSubject { Value = 3m });
        var handler = new TestHttpHandler();
        handler.Answer(ModemUrl, """{"channels":[{"id":1}]}""");
        var mail = new VirtualProperty { Expression = "/Alice/Email ?? 'missing'", DataType = VirtualDataType.Text };
        var entries = new Dictionary<string, VirtualProperty>
        {
            ["Mail"] = mail,
            ["Note"] = new() { Path = "/Agent/Note", DataType = VirtualDataType.Text },
            ["Mirror"] = new() { Path = "/Hidden/Value", DataType = VirtualDataType.Text },
            ["Channels"] = new() { Json = "$.channels[*]", Source = "Modem", Key = "$.id", Items = new Dictionary<string, VirtualProperty> { ["Mail"] = mail } }
        };
        graph.Add("Device", graph.CreateHttpSubject(handler, new Dictionary<string, HttpSource> { ["Modem"] = new() { Url = ModemUrl } }, entries));
    }

    [Theory]
    [InlineData("/Device/Mail")]
    [InlineData("/Device/Channels[1]/Mail")]
    public async Task WhenExpressionOfHttpSubjectReadsEmailOfUser_ThenValueIsMissing(string path)
    {
        // Arrange
        var graph = new VirtualTestGraph();

        // Act
        AddHttpSubject(graph);
        await AsyncTestHelpers.WaitUntilAsync(() => graph.TryRead(path) is not null);

        // Assert
        Assert.Equal("missing", graph.Read(path));
    }

    [Theory]
    [InlineData("Note", "leads to no readable property")]
    [InlineData("Mirror", "belongs to access control")]
    public void WhenBindingOfHttpSubjectWritesProtectedTarget_ThenWriteThrows(string name, string message)
    {
        // Arrange
        var graph = new VirtualTestGraph();
        AddHttpSubject(graph);
        var property = graph.Root.Children["Device"].TryGetRegisteredSubject()!.TryGetProperty(name)!;

        // Act
        var exception = Assert.Throws<InvalidOperationException>(() => property.SetValue("5"));

        // Assert
        Assert.Contains(message, exception.Message);
        Assert.Equal("private", Assert.IsType<TestAgent>(graph.Root.Children["Agent"]).Note);
        Assert.Equal(3m, Assert.IsType<TestHiddenSubject>(graph.Root.Children["Hidden"]).Value);
    }

    [Fact]
    public void WhenPoliciesChange_ThenExpressionStillReads()
    {
        // Arrange
        var graph = new VirtualTestGraph();
        graph.Add("Meter", new TestMeter { Power = 4 });
        AddSolar(graph, "Double", new VirtualProperty { Expression = "/Meter/Power * 2", DataType = VirtualDataType.Number });
        var policiesChanged = new ManualResetEventSlim();
        graph.Authorization.PoliciesChanged += policiesChanged.Set;

        // Act
        graph.Add("Authorization", new global::HomeBlaze.Authorization.Authorization());
        Assert.True(policiesChanged.Wait(TestTimeouts.Default));
        graph.Add("Authorization", new global::HomeBlaze.Authorization.Authorization());

        // Assert
        Assert.Equal(8m, GetVirtualProperty(graph, "Double").GetValue());
        Assert.Equal(4m, Read(graph, "/Meter/Power"));
    }

    // Two properties read the path, because the reader answers the second one from what it remembers, without walking to the root.
    private static TestOrderedFolder CreateArea(VirtualTestGraph graph, VirtualProperty property)
    {
        var solar = graph.CreateVirtualSubject(new Dictionary<string, VirtualProperty>
        {
            ["Limit"] = new() { Expression = "7", DataType = VirtualDataType.Number },
            ["First"] = property,
            ["Second"] = property
        });
        var room = new TestOrderedFolder { Children = new() { ["Meter"] = new TestMeter { Power = 7 }, ["Solar"] = solar } };
        return new TestOrderedFolder(graph.Context) { Children = new() { ["Room"] = room } };
    }

    private static VirtualProperty Expression(string path) => new() { Expression = path, DataType = VirtualDataType.Number };

    // A read calculates the property again, so only what was published shows a value that was missed.
    private static ConcurrentDictionary<string, object?> RecordPublishedValues(VirtualTestGraph graph)
    {
        var values = new ConcurrentDictionary<string, object?>();
        graph.Context.GetPropertyChangeObservable(ImmediateScheduler.Instance).Subscribe(change => values[change.Property.Name] = change.GetNewValue<object?>());
        return values;
    }

    [Theory]
    [InlineData("/Area/Room/Meter/Power", false)]
    [InlineData("../Meter/Power", false)]
    [InlineData("../Meter/Power", true)]
    [InlineData("./Limit", false)]
    [InlineData("Limit", false)]
    public async Task WhenPoliciesBecomeAvailable_ThenTheNextStructureChangePublishesTheValues(string path, bool isBinding)
    {
        // Arrange: the reader still has the policies from before the root when the path is first resolved with the root
        var graph = new VirtualTestGraph(isRootLoaded: false);
        var values = RecordPublishedValues(graph);
        var elsewhere = new TestOrderedFolder();
        graph.Add("Elsewhere", elsewhere);
        graph.Add("Area", CreateArea(graph, isBinding ? new() { Path = path, DataType = VirtualDataType.Number } : Expression(path)));
        Assert.False(graph.Permissions.CanRead(graph.Root.TryGetRegisteredSubject()!));
        Assert.Null(values.GetValueOrDefault("First"));
        var policiesChanged = new TaskCompletionSource();
        graph.Authorization.PoliciesChanged += () => policiesChanged.TrySetResult();
        graph.IsRootLoaded = true;
        elsewhere.Children = new() { ["First"] = new TestMeter() };
        graph.Authorization.GetRoleNames();
        await policiesChanged.Task.WaitAsync(TestTimeouts.Default);

        // Act
        elsewhere.Children = [];

        // Assert
        Assert.Equal(7m, values.GetValueOrDefault("First"));
        Assert.Equal(7m, values.GetValueOrDefault("Second"));
    }

    [Theory]
    [InlineData("../Meter/Power")]
    [InlineData("./Limit")]
    [InlineData("Limit")]
    public void WhenAnAncestorReachesTheRoot_ThenTheValuesArePublished(string path)
    {
        // Arrange
        var graph = new VirtualTestGraph();
        var values = RecordPublishedValues(graph);
        var area = CreateArea(graph, Expression(path));
        Assert.Null(values.GetValueOrDefault("First"));

        // Act
        graph.Add("Area", area);

        // Assert
        Assert.Equal(7m, values.GetValueOrDefault("First"));
        Assert.Equal(7m, values.GetValueOrDefault("Second"));
    }

    [Theory]
    [InlineData("../Meter/Power")]
    [InlineData("./Limit")]
    public void WhenAnAncestorMovesToASubjectOutsideTheRoot_ThenTheValuesAreTakenAway(string path)
    {
        // Arrange
        var graph = new VirtualTestGraph();
        var values = RecordPublishedValues(graph);
        var area = CreateArea(graph, Expression(path));
        graph.Add("Area", area);
        Assert.Equal(7m, values["Second"]);

        // Act: held outside the root first, so that the virtual subject stays attached
        _ = new TestOrderedFolder(graph.Context) { Children = new() { ["Area"] = area } };
        graph.Remove("Area");

        // Assert
        Assert.Null(values["First"]);
        Assert.Null(values["Second"]);
    }

    [Theory]
    [InlineData("/Area/Room/Meter/Power")]
    [InlineData("../Meter/Power")]
    [InlineData("./Limit")]
    public void WhenAPathIsReadable_ThenItsPropertyDoesNotDependOnEveryStructureChange(string path)
    {
        // Arrange
        var graph = new VirtualTestGraph();

        // Act
        graph.Add("Area", CreateArea(graph, Expression(path)));

        // Assert: the version of the paths, which every structure change changes, is on no subject of the graph
        var property = VirtualExpression.ResolveProperty(graph.Resolver, "/Area/Room/Solar/Second", graph.Root, graph.Permissions)!;
        Assert.NotNull(property.GetValue());
        Assert.All(property.Reference.GetRequiredProperties().ToArray(), required => Assert.NotNull(required.Subject.TryGetRegisteredSubject()));
    }
}
