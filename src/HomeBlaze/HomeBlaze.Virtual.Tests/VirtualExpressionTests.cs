using System.Collections.Immutable;
using Namotion.Interceptor;
using HomeBlaze.Virtual.Runtime;
using HomeBlaze.Virtual.Tests.Testing;
using Namotion.Interceptor.Registry;

namespace HomeBlaze.Virtual.Tests;

public class VirtualExpressionTests
{
    [Theory]
    [InlineData("Power | raw")]
    [InlineData("Power | unit:Watt")]
    public void WhenAnExpressionHasAPipe_ThenItIsRejected(string text)
    {
        // Act
        var isParsed = VirtualExpression.TryParse(text, out _, out var error);

        // Assert
        Assert.False(isParsed);
        Assert.Equal("Pipes are not supported in a virtual property.", error);
    }

    [Fact]
    public void WhenAnAbsolutePathIsResolved_ThenItLeadsFromTheRoot()
    {
        // Arrange
        var graph = new VirtualTestGraph();
        graph.Add("Meter", new TestMeter { Power = 5 });

        // Act
        var property = VirtualExpression.ResolveProperty(graph.Resolver, "/Meter/Power", graph.Root, graph.Permissions);

        // Assert
        Assert.Equal(5m, property?.GetValue());
    }

    [Theory]
    [InlineData("Power")]
    [InlineData("./Power")]
    [InlineData("../Meter/Power")]
    public void WhenARelativePathIsResolved_ThenItLeadsFromTheScope(string path)
    {
        // Arrange
        var graph = new VirtualTestGraph();
        var meter = new TestMeter { Power = 9 };
        graph.Add("Meter", meter);

        // Act
        var property = VirtualExpression.ResolveProperty(graph.Resolver, path, meter, graph.Permissions);

        // Assert
        Assert.Equal(9m, property?.GetValue());
    }

    [Fact]
    public void WhenAValueDoesNotPublishItsChanges_ThenNoPropertyIsFound()
    {
        // Arrange
        var graph = new VirtualTestGraph();
        graph.Add("Total", new TestUnpublishedValue());

        // Act
        var property = VirtualExpression.ResolveProperty(graph.Resolver, "/Total/Value", graph.Root, graph.Permissions);

        // Assert
        Assert.Null(property);
    }

    [Theory]
    [InlineData("/Meter/ApiKey")]
    [InlineData("/Meter[/Power")]
    public void WhenAPathIsASecretOrMalformed_ThenNoPropertyIsFound(string path)
    {
        // Arrange
        var graph = new VirtualTestGraph();
        graph.Add("Meter", new TestMeter { Power = 1, ApiKey = "secret" });

        // Act
        var property = VirtualExpression.ResolveProperty(graph.Resolver, path, graph.Root, graph.Permissions);

        // Assert
        Assert.Null(property);
    }

    [Theory]
    [InlineData("/Meter/Power")]
    [InlineData("//Meter/Power")]
    public void WhenASubjectOnAnAbsolutePathIsReplaced_ThenADerivedPropertyThatResolvesThePathIsRecalculated(string path)
    {
        // Arrange
        var graph = new VirtualTestGraph();
        graph.Add("Meter", new TestMeter { Power = 4 });
        var registered = graph.Root.TryGetRegisteredSubject()!;

        // The second property resolves the path after the first one, so the resolver's cache of absolute paths has it.
        registered.AddDerivedProperty<decimal?>("First", subject =>
            (decimal?)VirtualExpression.ResolveProperty(graph.Resolver, path, subject, graph.Permissions)?.GetValue());
        var evaluations = 0;
        registered.AddDerivedProperty<decimal?>("Second", subject =>
        {
            evaluations++;
            return (decimal?)VirtualExpression.ResolveProperty(graph.Resolver, path, subject, graph.Permissions)?.GetValue();
        });
        var evaluationsBefore = evaluations;

        // Act
        graph.Add("Meter", new TestMeter { Power = 8 });

        // Assert
        Assert.True(evaluations > evaluationsBefore);
    }

    [Theory]
    [InlineData("/Meter/Power * 2", 42)]
    [InlineData("round(/Meter/Power / 2)", 11)]
    public void WhenAnExpressionIsEvaluated_ThenItComputesWithTheValuesOfItsPaths(string text, int expected)
    {
        // Arrange
        var graph = new VirtualTestGraph();
        graph.Add("Meter", new TestMeter { Power = 21 });
        Assert.True(VirtualExpression.TryParse(text, out var expression, out _));

        // Act
        var value = VirtualExpression.Evaluate(expression, graph.Resolver, graph.Root, graph.Permissions);

        // Assert
        Assert.Equal((decimal)expected, value.Value);
    }

    [Fact]
    public void WhenAnExpressionReadsTheChildOrderOfAFolder_ThenItLeavesOutTheChildrenTheReaderCannotRead()
    {
        // Arrange
        var graph = new VirtualTestGraph();
        var folder = new TestOrderedFolder();
        graph.Add("Folder", folder);
        folder.Children = new Dictionary<string, IInterceptorSubject>
        {
            ["Meter"] = new TestMeter(),
            ["Agent"] = new TestAgent()
        };
        folder.ChildOrder = ["Agent", "Meter"];
        Assert.True(VirtualExpression.TryParse("/Folder/ChildOrder", out var expression, out _));

        // Act
        var value = VirtualExpression.Evaluate(expression, graph.Resolver, graph.Root, graph.Permissions);

        // Assert
        Assert.Equal(new[] { "Meter" }, Assert.IsType<ImmutableArray<string>>(value.Value).ToArray());
    }

    [Theory]
    [InlineData("Power", true)]
    [InlineData("Host", false)]
    [InlineData("Energy", false)]
    public void WhenABindingTargetIsChecked_ThenOnlyAWritablePropertyThatIsNoConfigurationIsAllowed(string name, bool expected)
    {
        // Arrange
        var graph = new VirtualTestGraph();
        var meter = new TestMeter();
        graph.Add("Meter", meter);
        var property = meter.TryGetRegisteredProperty(name)!;

        // Act
        var canBind = VirtualExpression.CanBind(property);

        // Assert
        Assert.Equal(expected, canBind);
    }
}
