using System.Reactive.Concurrency;
using System.Text.Json;
using HomeBlaze.Virtual.Dictionaries;
using HomeBlaze.Virtual.Json;
using HomeBlaze.Virtual.Model;
using HomeBlaze.Virtual.Runtime;
using HomeBlaze.Virtual.Tests.Testing;
using HomeBlaze.Virtual.Validation;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Change;

namespace HomeBlaze.Virtual.Tests.Dictionaries;

public class JsonDictionaryTests
{
    private static readonly VirtualEntryRules Rules = new("test subject", [], ["Meter", "Modem"]);

    private readonly VirtualTestGraph _graph = new();
    private VirtualRuntime _runtime = null!;
    private JsonEntryTestSubject _subject = null!;

    private JsonDictionary Dictionary => _runtime.JsonDictionaries.Single();

    private static IReadOnlyDictionary<string, VirtualProperty> Entries(IReadOnlyDictionary<string, VirtualProperty>? extraItems = null)
    {
        var items = new Dictionary<string, VirtualProperty>
        {
            ["Snr"] = new() { Json = "$.snr", DataType = VirtualDataType.Number },
            ["Double"] = new() { Expression = "./Snr * 2", DataType = VirtualDataType.Number }
        };
        foreach (var (name, item) in extraItems ?? new Dictionary<string, VirtualProperty>())
        {
            items[name] = item;
        }

        return new Dictionary<string, VirtualProperty>
        {
            ["Channels"] = new() { Json = "$.channels[*]", Source = "Modem", Key = "$.id", Items = items }
        };
    }

    private void Create(IReadOnlyDictionary<string, VirtualProperty>? extraItems = null)
    {
        _runtime = new VirtualRuntime(_graph.Resolver, NullLogger.Instance);
        _subject = new JsonEntryTestSubject(Entries(extraItems), _runtime, Rules);
        _graph.Add("Test", _subject);
    }

    // As the polling does it: keeps and publishes the values of the existing children, then reconciles the key set.
    private void Answer(string json)
    {
        var result = Evaluate(json);
        Keep(result);
        Dictionary.Reconcile(result);
    }

    private JsonDictionaryResult Evaluate(string json)
    {
        using var document = JsonDocument.Parse(json);
        return Dictionary.Evaluate(document.RootElement);
    }

    private void Keep(JsonDictionaryResult result)
    {
        List<JsonEntry>? changedEntries = null;
        Dictionary.Keep(result, ref changedEntries);
        foreach (var entry in changedEntries ?? [])
        {
            entry.Publish();
        }
    }

    private IReadOnlyDictionary<string, VirtualNode> Children() =>
        (IReadOnlyDictionary<string, VirtualNode>)_subject.TryGetRegisteredSubject()!.TryGetProperty("Channels")!.GetValue()!;

    [Fact]
    public void WhenAnAnswerHasItems_ThenEachKeyBecomesAChildWithItsValues()
    {
        // Arrange
        Create();

        // Act
        Answer("""{"channels":[{"id":1,"snr":40},{"id":15,"snr":38}]}""");

        // Assert
        Assert.Equal(["1", "15"], Children().Keys);
        Assert.Equal(40m, _graph.Read("/Test/Channels[1]/Snr"));
        Assert.Equal(80m, _graph.Read("/Test/Channels[1]/Double"));
        Assert.Equal(38m, _graph.Read("/Test/Channels[15]/Snr"));
    }

    [Fact]
    public void WhenAnAnswerHasTheKeysOutOfOrder_ThenTheChildrenAreOrderedByKey()
    {
        // Arrange
        Create();

        // Act
        Answer("""{"channels":[{"id":15,"snr":1},{"id":2,"snr":2},{"id":10,"snr":3},{"id":1,"snr":4}]}""");

        // Assert
        Assert.Equal(["1", "2", "10", "15"], Children().Keys);
    }

    [Fact]
    public void WhenKeysMixNumbersAndText_ThenNumbersComeFirstByValueAndTextFollowsOrdinally()
    {
        // Arrange
        Create();

        // Act
        Answer("""{"channels":[{"id":"b"},{"id":"10"},{"id":"B"},{"id":"1"},{"id":"-1"},{"id":"1.5"},{"id":"01"},{"id":"a"}]}""");

        // Assert
        Assert.Equal(["-1", "01", "1", "1.5", "10", "B", "a", "b"], Children().Keys);
    }

    [Fact]
    public void WhenAKeyIsAddedByAReorderedAnswer_ThenTheChildrenStayOrderedByKey()
    {
        // Arrange
        Create();
        Answer("""{"channels":[{"id":31,"snr":40},{"id":1,"snr":38}]}""");

        // Act
        Answer("""{"channels":[{"id":31,"snr":40},{"id":2,"snr":39},{"id":1,"snr":38}]}""");

        // Assert
        Assert.Equal(["1", "2", "31"], Children().Keys);
    }

    [Fact]
    public void WhenAKeyDisappearsAndAnotherAppears_ThenOnlyThoseChildrenChange()
    {
        // Arrange
        Create();
        Answer("""{"channels":[{"id":1,"snr":40},{"id":15,"snr":38}]}""");
        var first = Children()["1"];

        // Act
        Answer("""{"channels":[{"id":1,"snr":41},{"id":7,"snr":30}]}""");

        // Assert
        Assert.Equal(["1", "7"], Children().Keys);
        Assert.Same(first, Children()["1"]);
        Assert.Equal(41m, _graph.Read("/Test/Channels[1]/Snr"));
        Assert.Equal(30m, _graph.Read("/Test/Channels[7]/Snr"));
        Assert.Null(VirtualExpression.ResolveProperty(_graph.Resolver, "/Test/Channels[15]/Snr", _graph.Root));
    }

    [Fact]
    public void WhenTheKeysAreTheSameInAnotherOrder_ThenTheDictionaryIsNotAssignedAgain()
    {
        // Arrange
        Create();
        Answer("""{"channels":[{"id":1,"snr":40},{"id":15,"snr":38}]}""");
        var children = Children();
        var writes = 0;
        using var subscription = _graph.Context.GetPropertyChangeObservable(ImmediateScheduler.Instance).Subscribe(change =>
        {
            if (change.Property.Name == "Channels")
            {
                writes++;
            }
        });

        // Act
        Answer("""{"channels":[{"id":15,"snr":38},{"id":1,"snr":40}]}""");
        Answer("""{"channels":[{"id":15,"snr":20},{"id":1,"snr":21}]}""");

        // Assert
        Assert.Equal(0, writes);
        Assert.Same(children, Children());
        Assert.Equal(21m, _graph.Read("/Test/Channels[1]/Snr"));
        Assert.Equal(20m, _graph.Read("/Test/Channels[15]/Snr"));
    }

    [Fact]
    public void WhenAChildIsAdded_ThenItsValuesAreThereWhenTheDictionaryChangeIsObserved()
    {
        // Arrange
        Create();
        Answer("""{"channels":[{"id":1,"snr":40}]}""");
        var observed = new List<object?>();
        using var subscription = _graph.Context.GetPropertyChangeObservable(ImmediateScheduler.Instance).Subscribe(change =>
        {
            if (change.Property.Name == "Channels" &&
                change.GetNewValue<IReadOnlyDictionary<string, VirtualNode>>() is { } children &&
                children.TryGetValue("7", out var added))
            {
                observed.Add(added.TryGetRegisteredSubject()?.TryGetProperty("Snr")?.GetValue());
            }
        });

        // Act
        Answer("""{"channels":[{"id":1,"snr":40},{"id":7,"snr":38}]}""");

        // Assert
        Assert.Equal([38m], observed);
    }

    [Fact]
    public void WhenAChildIsAdded_ThenItsFirstValueIsPublishedOnceAndNotAgainForTheSameValue()
    {
        // Arrange
        Create();
        Answer("""{"channels":[{"id":1,"snr":40}]}""");
        var changes = new List<object?>();
        using var subscription = _graph.Context.GetPropertyChangeObservable(ImmediateScheduler.Instance).Subscribe(change =>
        {
            if (change.Property.Name == "Snr" && change.Property.Subject is VirtualNode { Title: "7" })
            {
                changes.Add(change.GetNewValue<object?>());
            }
        });

        // Act
        Answer("""{"channels":[{"id":1,"snr":40},{"id":7,"snr":38}]}""");
        var changesOfTheFirstAnswer = changes.ToArray();
        Answer("""{"channels":[{"id":1,"snr":40},{"id":7,"snr":38}]}""");

        // Assert
        Assert.Equal([38m], changesOfTheFirstAnswer);
        Assert.Equal([38m], changes);
    }

    [Fact]
    public void WhenAChildAttachesAfterItWasHandedOver_ThenItStartsEmpty()
    {
        // Arrange
        Create();
        Answer("""{"channels":[{"id":1,"snr":40}]}""");
        _graph.Remove("Test");
        var result = Evaluate("""{"channels":[{"id":1,"snr":40},{"id":7,"snr":38}]}""");
        Dictionary.Reconcile(result);

        // Act
        _graph.Add("Test", _subject);
        var beforeKeep = _graph.Read("/Test/Channels[7]/Snr");
        Keep(result);

        // Assert
        Assert.Null(beforeKeep);
        Assert.Equal(38m, _graph.Read("/Test/Channels[7]/Snr"));
        Assert.Equal(76m, _graph.Read("/Test/Channels[7]/Double"));
    }

    [Fact]
    public void WhenAnEndedRunReconcilesAfterTheCurrentRun_ThenTheNextAnswerOfTheCurrentRunCorrectsTheChildren()
    {
        // Arrange: the current run has reconciled its keys; the answer of an ended run adds a key and is reconciled late.
        // An observer fails after its write, so the property keeps the late keys although the reconciliation threw.
        Create();
        var endedRunResult = Evaluate("""{"channels":[{"id":1,"snr":40},{"id":15,"snr":38},{"id":7,"snr":30}]}""");
        Answer("""{"channels":[{"id":1,"snr":41},{"id":15,"snr":39}]}""");
        var first = Children()["1"];
        var failNextChange = true;
        using var subscription = _subject.TryGetRegisteredSubject()!.TryGetProperty("Channels")!.Reference.SubscribeInline(
            (in SubjectPropertyChange _) =>
            {
                if (failNextChange)
                {
                    failNextChange = false;
                    throw new InvalidOperationException("The observer failed.");
                }
            });
        Assert.Throws<InvalidOperationException>(() => Dictionary.Reconcile(endedRunResult));
        Assert.Equal(["1", "7", "15"], Children().Keys);

        // Act
        Answer("""{"channels":[{"id":1,"snr":42},{"id":15,"snr":36}]}""");

        // Assert
        Assert.Equal(["1", "15"], Children().Keys);
        Assert.Same(first, Children()["1"]);
        Assert.Equal((42m, 36m), (_graph.Read("/Test/Channels[1]/Snr"), _graph.Read("/Test/Channels[15]/Snr")));
    }

    [Theory]
    [InlineData("""{}""")]
    [InlineData("""{"channels":null}""")]
    [InlineData("""{"channels":5}""")]
    public void WhenTheArrayIsMissing_ThenTheChildrenStayWithoutValuesAndTheMessageSaysWhy(string answer)
    {
        // Arrange
        Create();
        Answer("""{"channels":[{"id":1,"snr":40},{"id":15,"snr":38}]}""");
        var children = Children();

        // Act
        Answer(answer);

        // Assert
        Assert.Same(children, Children());
        Assert.Null(_graph.Read("/Test/Channels[1]/Snr"));
        Assert.Null(_graph.Read("/Test/Channels[15]/Snr"));
        Assert.Equal<string>(["Channels: The query finds no array."], Dictionary.GetMessages());
    }

    [Fact]
    public void WhenTheArrayIsMissingAndThenEmpty_ThenTheChildrenStayAndAreThenRemoved()
    {
        // Arrange
        Create();
        Answer("""{"channels":[{"id":1,"snr":40},{"id":15,"snr":38}]}""");

        // Act
        Answer("""{"other":[]}""");
        var keysWhileMissing = Children().Keys.ToArray();
        Answer("""{"channels":[]}""");

        // Assert
        Assert.Equal(["1", "15"], keysWhileMissing);
        Assert.Empty(Children());
        Assert.Empty(Dictionary.GetMessages());
    }

    [Fact]
    public void WhenTheEmptyResultIsKept_ThenTheChildrenStayWithoutValuesAndTheMessagesAreCleared()
    {
        // Arrange
        Create();
        Answer("""{"channels":[{"id":1,"snr":40}]}""");
        Answer("""{}""");

        // Act
        Keep(JsonDictionaryResult.Empty);
        Dictionary.Reconcile(JsonDictionaryResult.Empty);

        // Assert
        Assert.Equal(["1"], Children().Keys);
        Assert.Null(_graph.Read("/Test/Channels[1]/Snr"));
        Assert.Empty(Dictionary.GetMessages());
    }

    [Fact]
    public void WhenTheArrayIsEmpty_ThenAllChildrenAreRemoved()
    {
        // Arrange
        Create();
        Answer("""{"channels":[{"id":1,"snr":40},{"id":15,"snr":38}]}""");

        // Act
        Answer("""{"channels":[]}""");

        // Assert
        Assert.Empty(Children());
        Assert.Null(VirtualExpression.ResolveProperty(_graph.Resolver, "/Test/Channels[1]/Snr", _graph.Root));
    }

    [Fact]
    public void WhenItemEntriesFail_ThenTheMessageCountsTheItems()
    {
        // Arrange
        Create();
        Assert.True(JsonQuery.TryParse("$.snr", null, out var query, out _));
        using var text = JsonDocument.Parse("""{"snr":"x"}""");
        Assert.False(query.TryEvaluate(text.RootElement, VirtualDataType.Number, out _, out var error));

        // Act
        Answer("""{"channels":[{"id":1,"snr":"x"},{"id":2,"snr":3},{"id":15,"snr":"x"}]}""");

        // Assert
        Assert.Equal<string>([$"Channels[*]/Snr: {error} (2 items)"], Dictionary.GetMessages());
        Assert.Equal(3m, _graph.Read("/Test/Channels[2]/Snr"));
        Assert.Null(_graph.Read("/Test/Channels[1]/Snr"));
    }

    [Fact]
    public void WhenOneItemEntryFails_ThenTheMessageSaysOneItem()
    {
        // Arrange
        Create();

        // Act
        Answer("""{"channels":[{"id":1,"snr":"x"},{"id":2,"snr":3}]}""");

        // Assert
        Assert.EndsWith(" (1 item)", Assert.Single(Dictionary.GetMessages()));
    }

    [Fact]
    public void WhenItemsAreSkipped_ThenTheMessageCountsThem()
    {
        // Arrange
        Create();

        // Act
        Answer("""{"channels":[{"id":1,"snr":40},{"snr":38}]}""");

        // Assert
        Assert.Equal<string>(["Channels: 1 item without a usable key"], Dictionary.GetMessages());
        Assert.Equal(["1"], Children().Keys);
    }

    [Fact]
    public void WhenAnItemEntryIsRejected_ThenTheOtherItemEntriesStillWork()
    {
        // Arrange
        Create(new Dictionary<string, VirtualProperty> { ["Bad"] = new() { Json = "$.bad" } });

        // Act
        Answer("""{"channels":[{"id":1,"snr":40,"bad":1}]}""");

        // Assert
        var child = Children()["1"].TryGetRegisteredSubject()!;
        Assert.Null(child.TryGetProperty("Bad"));
        Assert.Equal(40m, child.TryGetProperty("Snr")!.GetValue());
    }

    [Fact]
    public void WhenAnItemEntryHasAnAggregate_ThenItCombinesTheValuesOfItsItem()
    {
        // Arrange
        Create(new Dictionary<string, VirtualProperty>
        {
            ["Timeouts"] = new() { Json = "$.events[?@.code == 'T3']", Aggregate = VirtualAggregate.Count, DataType = VirtualDataType.Number }
        });

        // Act
        Answer("""{"channels":[{"id":1,"events":[{"code":"T3"},{"code":"T4"},{"code":"T3"}]},{"id":2,"events":[]},{"id":3}]}""");

        // Assert
        Assert.Equal(2m, _graph.Read("/Test/Channels[1]/Timeouts"));
        Assert.Equal(0m, _graph.Read("/Test/Channels[2]/Timeouts"));
        Assert.Null(_graph.Read("/Test/Channels[3]/Timeouts"));
        Assert.Empty(Dictionary.GetMessages());
    }

    [Fact]
    public void WhenAChildIsAdded_ThenItsEntryIsNamedWithItsKey()
    {
        // Arrange
        Create();

        // Act
        Answer("""{"channels":[{"id":1,"snr":40}]}""");

        // Assert
        var entry = Assert.Single(Children()["1"].Item!.Entries);
        Assert.Equal("Channels[1]/Snr", entry!.Path);
        Assert.Equal("Modem", entry.Source);
        Assert.Equal("Channels", Dictionary.Path);
        Assert.Equal("Modem", Dictionary.Source);
        Assert.Empty(_runtime.JsonEntries);
    }

    [Fact]
    public void WhenTheSubjectAttachesAgain_ThenTheDictionaryIsNotAddedTwice()
    {
        // Arrange
        Create();
        Answer("""{"channels":[{"id":1,"snr":40}]}""");

        // Act
        _graph.Remove("Test");
        _graph.Add("Test", _subject);

        // Assert
        Assert.Single(_runtime.JsonDictionaries);
        Assert.Single(Children()["1"].Item!.Entries);
        Assert.Equal(40m, _graph.Read("/Test/Channels[1]/Snr"));
    }
}
