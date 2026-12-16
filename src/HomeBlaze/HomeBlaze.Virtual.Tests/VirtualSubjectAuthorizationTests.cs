using HomeBlaze.Abstractions;
using HomeBlaze.Authorization;
using HomeBlaze.Virtual.Model;
using HomeBlaze.Virtual.Runtime;
using HomeBlaze.Virtual.Tests.Testing;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Testing;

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
}
