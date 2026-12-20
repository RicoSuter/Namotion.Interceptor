using System.Reactive.Concurrency;
using System.Text.Json;
using HomeBlaze.Abstractions;
using HomeBlaze.Virtual.Http;
using HomeBlaze.Virtual.Model;
using HomeBlaze.Virtual.Runtime;
using HomeBlaze.Virtual.Tests.Testing;
using HomeBlaze.Virtual.Validation;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Change;

namespace HomeBlaze.Virtual.Tests.Http;

public class JsonEntryTests
{
    private static readonly VirtualEntryRules Rules = new("test subject", [], ["Meter"]);

    private static JsonElement Document(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static IReadOnlyDictionary<string, VirtualProperty> Entries() => new Dictionary<string, VirtualProperty>
    {
        ["Power"] = new() { Json = "power", Source = "Meter", DataType = VirtualDataType.Number, State = new VirtualState { Title = "Power" } },
        ["Pv"] = new() { Properties = new Dictionary<string, VirtualProperty>
        {
            ["Voltage"] = new() { Json = "volt", Source = "Meter", DataType = VirtualDataType.Number }
        } }
    };

    private static (VirtualTestGraph Graph, JsonEntryTestSubject Subject, VirtualRuntime Runtime) Create()
    {
        var graph = new VirtualTestGraph();
        var runtime = new VirtualRuntime(graph.Resolver, graph.TimeProvider, NullLogger.Instance);
        var subject = new JsonEntryTestSubject(Entries(), runtime, Rules);
        graph.Add("Test", subject);
        return (graph, subject, runtime);
    }

    private static object? Read(IInterceptorSubject subject, string name) =>
        subject.TryGetRegisteredSubject()!.TryGetProperty(name)!.GetValue();

    [Fact]
    public void WhenTheSubjectAttaches_ThenJsonEntriesBecomeProperties()
    {
        // Act
        var (_, subject, runtime) = Create();

        // Assert
        Assert.Equal(["Power", "Pv/Voltage"], runtime.JsonEntries.Select(entry => entry.Path));
        Assert.All(runtime.JsonEntries, entry => Assert.Equal("Meter", entry.Source));
        var registered = subject.TryGetRegisteredSubject()!;
        Assert.Null(registered.TryGetProperty("Power")!.GetValue());
        Assert.False(registered.TryGetProperty("Power")!.HasSetter);
        Assert.NotNull(registered.TryGetProperty("Power")!.TryGetAttribute(KnownAttributes.State));
        var nested = (IInterceptorSubject)registered.TryGetProperty("Pv")!.GetValue()!;
        Assert.NotNull(nested.TryGetRegisteredSubject()!.TryGetProperty("Voltage"));
    }

    [Fact]
    public void WhenAValueIsKeptAndPublished_ThenThePropertyChanges()
    {
        // Arrange
        var (graph, subject, runtime) = Create();
        var changes = new List<object?>();
        using var subscription = graph.Context.GetPropertyChangeObservable(ImmediateScheduler.Instance).Subscribe(change =>
        {
            if (change.Property.Name == "Power")
            {
                changes.Add(change.GetNewValue<object?>());
            }
        });
        var entry = runtime.JsonEntries[0];

        // Act
        var changed = entry.Keep(entry.Evaluate(Document("""{"power":52.5}""")));
        var changesBeforePublish = changes.Count;
        entry.Publish();

        // Assert
        Assert.True(changed);
        Assert.Equal(0, changesBeforePublish);
        Assert.Equal(52.5m, Read(subject, "Power"));
        Assert.Equal([52.5m], changes);
    }

    [Fact]
    public void WhenADocumentIsEvaluated_ThenTheEntryDoesNotChange()
    {
        // Arrange
        var (_, _, runtime) = Create();
        var entry = runtime.JsonEntries[0];

        // Act
        var result = entry.Evaluate(Document("""{"power":52.5}"""));

        // Assert
        Assert.Equal(new JsonEntryResult(52.5m, null), result);
        Assert.Null(entry.Value);
    }

    [Fact]
    public void WhenTheSameValueIsKeptAgain_ThenItIsNoChange()
    {
        // Arrange
        var (_, _, runtime) = Create();
        var entry = runtime.JsonEntries[0];
        entry.Keep(entry.Evaluate(Document("""{"power":1}""")));

        // Act & Assert
        Assert.False(entry.Keep(entry.Evaluate(Document("""{"power":1.0}"""))));
        Assert.True(entry.Keep(entry.Evaluate(Document("""{"power":2}"""))));
    }

    [Fact]
    public void WhenAFieldIsMissing_ThenThereIsNoValueAndNoError()
    {
        // Arrange
        var (_, subject, runtime) = Create();
        var entry = runtime.JsonEntries[0];
        entry.Keep(entry.Evaluate(Document("""{"power":1}""")));
        entry.Publish();

        // Act
        var changed = entry.Keep(entry.Evaluate(Document("""{"other":1}""")));
        entry.Publish();

        // Assert
        Assert.True(changed);
        Assert.Null(entry.Value);
        Assert.Null(entry.Error);
        Assert.Null(Read(subject, "Power"));
    }

    [Fact]
    public void WhenTheValueHasTheWrongType_ThenThereIsAnErrorAndNoValue()
    {
        // Arrange
        var (_, _, runtime) = Create();
        var entry = runtime.JsonEntries[0];
        entry.Keep(entry.Evaluate(Document("""{"power":1}""")));

        // Act
        var changed = entry.Keep(entry.Evaluate(Document("""{"power":"high"}""")));

        // Assert
        Assert.True(changed);
        Assert.Null(entry.Value);
        Assert.NotNull(entry.Error);
    }

    [Fact]
    public void WhenTheEmptyResultIsKept_ThenValueAndErrorAreCleared()
    {
        // Arrange
        var (_, _, runtime) = Create();
        var entry = runtime.JsonEntries[0];
        entry.Keep(entry.Evaluate(Document("""{"power":"high"}""")));

        // Act
        entry.Keep(JsonEntryResult.Empty);

        // Assert
        Assert.Null(entry.Value);
        Assert.Null(entry.Error);
    }

    [Fact]
    public void WhenTheSubjectAttachesAgain_ThenTheEntriesAreNotAddedTwice()
    {
        // Arrange
        var (graph, subject, runtime) = Create();

        // Act
        graph.Remove("Test");
        graph.Add("Test", subject);

        // Assert
        Assert.Equal(2, runtime.JsonEntries.Count);
    }
}
