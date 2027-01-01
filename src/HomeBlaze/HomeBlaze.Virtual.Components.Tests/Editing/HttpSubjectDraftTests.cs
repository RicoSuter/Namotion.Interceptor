using HomeBlaze.Authorization;
using HomeBlaze.Services;
using HomeBlaze.Virtual.Components.Editing;
using HomeBlaze.Virtual.Model;
using HomeBlaze.Virtual.Validation;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking;

namespace HomeBlaze.Virtual.Components.Tests.Editing;

public class HttpSubjectDraftTests
{
    private readonly SubjectPathResolver _resolver = new(InterceptorSubjectContext.Create(), () => null);
    private readonly HttpSubject _subject;

    public HttpSubjectDraftTests()
    {
        _subject = new HttpSubject(_resolver, new AuthorizationService(InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry(), () => null), NullLogger<HttpSubject>.Instance);
    }

    private static VirtualProperty Json(string query, string source, VirtualAggregate? aggregate = null) =>
        new() { Json = query, Source = source, Aggregate = aggregate, DataType = VirtualDataType.Number, State = new VirtualState() };

    private HttpSubjectDraft CreateDraft(Dictionary<string, HttpSource>? sources, Dictionary<string, VirtualProperty>? properties)
    {
        _subject.Sources = sources;
        _subject.Properties = properties;
        return HttpSubjectDraft.From(_subject);
    }

    [Fact]
    public void WhenADraftIsAppliedUnchanged_ThenTheSubjectHasEqualSourcesAndEntries()
    {
        // Arrange
        var sources = new Dictionary<string, HttpSource>
        {
            ["upstream"] = new() { Url = "http://modem.local/upstream", Interval = TimeSpan.FromSeconds(30) },
            ["downstream"] = new() { Url = "http://modem.local/downstream" }
        };
        var properties = new Dictionary<string, VirtualProperty>
        {
            ["Channels"] = Json("$.channels[*]", "upstream", VirtualAggregate.Count),
            ["Power"] = Json("$.channels[0].power", "upstream"),
            ["Down"] = new() { Properties = new Dictionary<string, VirtualProperty> { ["Channels"] = Json("$.channels[*]", "downstream", VirtualAggregate.Count) } },
            ["AllLocked"] = new() { Expression = "./Channels == 4", DataType = VirtualDataType.Boolean }
        };
        _subject.Title = "Modem";
        var draft = CreateDraft(sources, properties);

        // Act
        draft.ApplyTo(_subject);

        // Assert
        Assert.Equal("Modem", _subject.Title);
        Assert.NotSame(sources, _subject.Sources);
        Assert.Equal(sources, _subject.Sources);
        Assert.NotSame(properties, _subject.Properties);
        Assert.Equal(properties["Channels"], _subject.Properties!["Channels"]);
        Assert.Equal(properties["Power"], _subject.Properties["Power"]);
        Assert.Equal(properties["Down"].Properties!["Channels"], _subject.Properties["Down"].Properties!["Channels"]);
        Assert.Equal(properties["AllLocked"], _subject.Properties["AllLocked"]);
        Assert.Empty(draft.Entries.Validate());
        Assert.Empty(draft.ValidateSources());
    }

    [Fact]
    public void WhenAllSourcesAreRemoved_ThenTheSubjectHasNone()
    {
        // Arrange
        var draft = CreateDraft(new Dictionary<string, HttpSource> { ["meter"] = new() { Url = "http://meter.local" } }, null);

        // Act
        draft.RemoveSource(draft.Sources[0]);
        draft.ApplyTo(_subject);

        // Assert
        Assert.Null(_subject.Sources);
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(0, false)]
    public void WhenAPropertyIsAdded_ThenItIsAJsonEntryOfTheOnlySourceOrAnExpressionWithoutSources(int sourceCount, bool isJson)
    {
        // Arrange
        var sources = Enumerable.Range(1, sourceCount).ToDictionary(number => $"source{number}", _ => new HttpSource { Url = "http://meter.local" });
        var draft = CreateDraft(sources, null);

        // Act
        var entry = draft.Entries.AddProperty(null);

        // Assert
        Assert.Equal(isJson ? VirtualEntryKind.Json : VirtualEntryKind.Expression, entry.Kind);
        Assert.Same(draft.Sources.FirstOrDefault(), entry.Source);
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(2, false)]
    public void WhenAnEntryBecomesAJsonEntry_ThenTheOnlySourceIsSelected(int sourceCount, bool isSelected)
    {
        // Arrange
        var sources = Enumerable.Range(1, sourceCount).ToDictionary(number => $"source{number}", _ => new HttpSource { Url = "http://meter.local" });
        var draft = CreateDraft(sources, new Dictionary<string, VirtualProperty> { ["Power"] = new() { Expression = "1", DataType = VirtualDataType.Number } });
        var entry = draft.Entries.Find("Power")!;

        // Act
        entry.SetKind(VirtualEntryKind.Json, draft.Sources);

        // Assert
        Assert.Equal(VirtualEntryKind.Json, entry.Kind);
        Assert.Equal(isSelected ? draft.Sources[0] : null, entry.Source);
    }

    [Fact]
    public void WhenASourceIsRenamed_ThenItsEntriesReadTheNewNameAlsoWhenNested()
    {
        // Arrange
        var draft = CreateDraft(
            new Dictionary<string, HttpSource> { ["upstream"] = new() { Url = "http://modem.local/upstream" } },
            new Dictionary<string, VirtualProperty>
            {
                ["Channels"] = Json("$.channels[*]", "upstream", VirtualAggregate.Count),
                ["Up"] = new() { Properties = new Dictionary<string, VirtualProperty> { ["Channels"] = Json("$.channels[*]", "upstream", VirtualAggregate.Count) } }
            });

        // Act
        draft.Sources[0].Name = "up";

        // Assert
        var properties = draft.Entries.ToProperties()!;
        Assert.Equal("up", properties["Channels"].Source);
        Assert.Equal("up", properties["Up"].Properties!["Channels"].Source);
        Assert.Empty(draft.Entries.Validate());
    }

    [Fact]
    public void WhenASourceIsRenamedThroughTheNameOfAnother_ThenTheEntriesOfTheOtherStay()
    {
        // Arrange
        var draft = CreateDraft(
            new Dictionary<string, HttpSource> { ["up"] = new() { Url = "http://modem.local/up" }, ["down"] = new() { Url = "http://modem.local/down" } },
            new Dictionary<string, VirtualProperty> { ["Up"] = Json("$.a", "up"), ["Down"] = Json("$.b", "down") });
        var down = draft.Sources[1];

        // Act: typed letter by letter, the name of the second source equals the first one for a moment.
        down.Name = "up";
        down.Name = "upper";

        // Assert
        var properties = draft.Entries.ToProperties()!;
        Assert.Equal("up", properties["Up"].Source);
        Assert.Equal("upper", properties["Down"].Source);
    }

    [Fact]
    public void WhenAUsedSourceIsRemoved_ThenItsEntryHasAnIssue()
    {
        // Arrange
        var draft = CreateDraft(
            new Dictionary<string, HttpSource> { ["meter"] = new() { Url = "http://meter.local" } },
            new Dictionary<string, VirtualProperty> { ["Power"] = Json("$.power", "meter") });

        // Act
        draft.RemoveSource(draft.Sources[0]);

        // Assert
        var issue = Assert.Single(draft.Entries.Validate());
        Assert.Equal("Power", issue.Path);
        Assert.Equal("There is no source named meter.", issue.Message);
    }

    [Fact]
    public void WhenASourceIsNamedAfterTheMissingSourceOfAnEntry_ThenTheEditBindsTheEntryAndItFollowsLaterRenames()
    {
        // Arrange
        var draft = CreateDraft(null, new Dictionary<string, VirtualProperty> { ["Power"] = Json("$.power", "meter") });
        var state = new VirtualEditorState(_subject, "HTTP subject", draft.Entries, _resolver, draft);
        var entry = draft.Entries.Find("Power")!;
        var before = draft.ResolveSource(entry);
        var source = draft.AddSource();

        // Act: without a render in between, which would resolve the source of a selected entry.
        state.Edit(() => source.Name = "meter");
        state.Edit(() => source.Name = "meter2");

        // Assert
        Assert.Null(before);
        Assert.Same(source, draft.ResolveSource(entry));
        Assert.Equal("meter2", draft.Entries.ToProperties()!["Power"].Source);
        Assert.Empty(state.Issues);
    }

    [Fact]
    public void WhenTwoSourcesHaveOneName_ThenBothHaveAnIssueOfTheName()
    {
        // Arrange
        var draft = CreateDraft(null, null);
        var first = draft.AddSource();
        var second = draft.AddSource();
        first.Url = second.Url = "http://meter.local";

        // Act
        second.Name = first.Name;
        var issues = draft.ValidateSources();

        // Assert
        Assert.Equal("Source", first.Name);
        Assert.Equal(new VirtualPropertyIssue("Source", VirtualIssueField.Name, "The name is used by another source."), issues[first]);
        Assert.Equal(new VirtualPropertyIssue("Source", VirtualIssueField.Name, "The name is used by another source."), issues[second]);
    }

    [Fact]
    public void WhenASourceIsAdded_ThenItHasANewNameAndAnIssueUntilItHasAUrl()
    {
        // Arrange
        var draft = CreateDraft(new Dictionary<string, HttpSource> { ["Source"] = new() { Url = "http://meter.local" } }, null);

        // Act
        var source = draft.AddSource();
        var issueWithoutUrl = draft.ValidateSources()[source];
        source.Url = "http://meter.local";

        // Assert
        Assert.Equal("Source2", source.Name);
        Assert.Equal(new VirtualPropertyIssue("Source2", VirtualIssueField.Url, "The URL must be an absolute http or https URL."), issueWithoutUrl);
        Assert.Empty(draft.ValidateSources());
    }

    [Fact]
    public void WhenAnIntervalIsTooShort_ThenTheSourceHasTheIssueOfTheValidator()
    {
        // Arrange
        var draft = CreateDraft(new Dictionary<string, HttpSource> { ["meter"] = new() { Url = "http://meter.local" } }, null);

        // Act
        draft.Sources[0].Interval = TimeSpan.FromMilliseconds(500);

        // Assert
        Assert.Equal(new VirtualPropertyIssue("meter", VirtualIssueField.Interval, "The interval must be at least 1 second."), draft.ValidateSources()[draft.Sources[0]]);
    }

    [Theory]
    [InlineData("1.5", 15_000_000L)]
    [InlineData("79228162514264337593543950335", long.MaxValue)]
    [InlineData("-79228162514264337593543950335", long.MinValue)]
    public void WhenAnIntervalIsEnteredInSeconds_ThenItIsKeptWithinTheRangeOfADuration(string seconds, long expectedTicks)
    {
        // Arrange
        var source = new HttpSourceDraft("meter");

        // Act
        source.IntervalSeconds = decimal.Parse(seconds, System.Globalization.CultureInfo.InvariantCulture);

        // Assert
        Assert.Equal(TimeSpan.FromTicks(expectedTicks), source.Interval);
    }

    private static Dictionary<string, VirtualProperty> CreateDictionaryProperties() => new()
    {
        ["Downstream"] = new()
        {
            Properties = new Dictionary<string, VirtualProperty>
            {
                ["Channels"] = new()
                {
                    Json = "$.downstream.channels[*]",
                    Source = "downstream",
                    Key = "$.channelId",
                    Items = new Dictionary<string, VirtualProperty>
                    {
                        ["FrequencyHz"] = new() { Json = "$.frequency", DataType = VirtualDataType.Number },
                        ["Frequency"] = new() { Expression = "./FrequencyHz / 1000000", DataType = VirtualDataType.Number, State = new VirtualState { Title = "Frequency" } },
                        ["Snr"] = new()
                        {
                            Json = "$.snr",
                            DataType = VirtualDataType.Number,
                            State = new VirtualState { Title = "SNR (dB)" },
                            Attributes = new Dictionary<string, VirtualProperty> { ["Minimum"] = new() { Expression = "0", DataType = VirtualDataType.Number } }
                        },
                        ["WorstLevel"] = new() { Json = "$.levels[*]", Aggregate = VirtualAggregate.Minimum, DataType = VirtualDataType.Number }
                    }
                }
            }
        }
    };

    private static Dictionary<string, HttpSource> CreateDownstreamSources() =>
        new() { ["downstream"] = new HttpSource { Url = "http://modem.local/downstream" } };

    [Fact]
    public void WhenADraftWithADictionaryIsAppliedUnchanged_ThenTheDictionaryIsEqual()
    {
        // Arrange
        var properties = CreateDictionaryProperties();
        var draft = CreateDraft(CreateDownstreamSources(), properties);

        // Act
        draft.ApplyTo(_subject);

        // Assert
        var expected = properties["Downstream"].Properties!["Channels"];
        var actual = _subject.Properties!["Downstream"].Properties!["Channels"];
        Assert.Equal(expected.Json, actual.Json);
        Assert.Equal(expected.Source, actual.Source);
        Assert.Equal(expected.Key, actual.Key);
        Assert.Null(actual.Aggregate);
        Assert.Null(actual.Properties);
        Assert.Equal(expected.Items!.Keys, actual.Items!.Keys);
        foreach (var (name, item) in expected.Items)
        {
            Assert.Equal(item with { Attributes = null }, actual.Items[name] with { Attributes = null });
            Assert.Equal(item.Attributes?.ToList(), actual.Items[name].Attributes?.ToList());
        }

        Assert.Empty(draft.Entries.Validate());
    }

    [Fact]
    public void WhenAnItemEntryIsNotValid_ThenItsIssueFindsItsDraft()
    {
        // Arrange
        var properties = CreateDictionaryProperties();
        ((Dictionary<string, VirtualProperty>)properties["Downstream"].Properties!["Channels"].Items!)["Snr"] =
            new VirtualProperty { Json = "$.snr[", DataType = VirtualDataType.Number };
        var draft = CreateDraft(CreateDownstreamSources(), properties);

        // Act
        var issues = draft.Entries.Validate();

        // Assert
        var issue = Assert.Single(issues);
        Assert.Equal("Downstream/Channels[*]/Snr", issue.Path);
        var found = draft.Entries.Find(issue.Path);
        Assert.NotNull(found);
        Assert.Equal("Snr", found.Name);
        Assert.Equal(VirtualEntryKind.Json, found.Kind);
        Assert.Equal(issue.Path, found.GetPath());
    }

    [Fact]
    public void WhenAnAttributeOfAnItemEntryIsNotValid_ThenItsIssueFindsItsDraft()
    {
        // Arrange
        var properties = CreateDictionaryProperties();
        var items = (Dictionary<string, VirtualProperty>)properties["Downstream"].Properties!["Channels"].Items!;
        items["Snr"] = items["Snr"] with
        {
            Attributes = new Dictionary<string, VirtualProperty> { ["Minimum"] = new() { Json = "$.minimum", DataType = VirtualDataType.Number } }
        };
        var draft = CreateDraft(CreateDownstreamSources(), properties);

        // Act
        var issues = draft.Entries.Validate();

        // Assert
        var issue = Assert.Single(issues);
        Assert.Equal("Downstream/Channels[*]/Snr@Minimum", issue.Path);
        var found = draft.Entries.Find(issue.Path);
        Assert.NotNull(found);
        Assert.True(found.IsAttribute);
        Assert.False(found.IsItemEntry);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(0)]
    public void WhenADictionaryIsAdded_ThenItHasTheOnlySourceAndAnItemEntry(int sourceCount)
    {
        // Arrange
        var sources = Enumerable.Range(1, sourceCount).ToDictionary(number => $"source{number}", _ => new HttpSource { Url = "http://meter.local" });
        var draft = CreateDraft(sources, null);

        // Act
        var dictionary = draft.Entries.AddDictionary(null);
        var second = draft.Entries.AddDictionary(dictionary.Properties[0]);

        // Assert
        Assert.Equal(VirtualEntryKind.Dictionary, dictionary.Kind);
        Assert.Equal("Dictionary", dictionary.Name);
        Assert.Equal("Dictionary2", second.Name);
        Assert.Null(second.Parent);
        Assert.Same(draft.Sources.FirstOrDefault(), dictionary.Source);
        Assert.Equal(string.Empty, dictionary.Json);
        Assert.Equal(string.Empty, dictionary.Key);
        var item = Assert.Single(dictionary.Properties);
        Assert.Equal("Value", item.Name);
        Assert.Equal(VirtualEntryKind.Json, item.Kind);
        Assert.True(item.IsItemEntry);
        Assert.Null(item.Source);
        Assert.Equal(VirtualDataType.Number, item.DataType);
        Assert.True(item.IsState);
        Assert.Equal("Dictionary[*]/Value", item.GetPath());
    }

    [Fact]
    public void WhenAPropertyIsAddedWithADictionarySelected_ThenItIsAJsonItemEntryWithoutSource()
    {
        // Arrange
        var draft = CreateDraft(CreateDownstreamSources(), CreateDictionaryProperties());
        var dictionary = draft.Entries.Find("Downstream/Channels")!;

        // Act
        var fromDictionary = draft.Entries.AddProperty(dictionary);
        var fromItem = draft.Entries.AddProperty(dictionary.Properties[0]);
        var subject = draft.Entries.AddSubject(dictionary.Properties[0]);

        // Assert
        Assert.Same(dictionary, fromDictionary.Parent);
        Assert.Same(dictionary, fromItem.Parent);
        Assert.Equal(VirtualEntryKind.Json, fromDictionary.Kind);
        Assert.Null(fromDictionary.Source);
        Assert.Equal("Property2", fromItem.Name);
        Assert.Equal(6, dictionary.Properties.Count);
        Assert.Same(dictionary.Parent, subject.Parent);
        Assert.Contains(subject, dictionary.Parent!.Properties);
    }

    [Fact]
    public void WhenAnItemEntryBecomesJson_ThenItGetsNoSource()
    {
        // Arrange
        var draft = CreateDraft(CreateDownstreamSources(), CreateDictionaryProperties());
        var item = draft.Entries.Find("Downstream/Channels[*]/Frequency")!;

        // Act
        item.SetKind(VirtualEntryKind.Json, draft.Sources);

        // Assert
        Assert.Equal(VirtualEntryKind.Json, item.Kind);
        Assert.Null(item.Source);
    }

    [Fact]
    public void WhenAnItemEntryHasASourceInTheConfiguration_ThenItSavesWithoutIt()
    {
        // Arrange
        var properties = CreateDictionaryProperties();
        var items = (Dictionary<string, VirtualProperty>)properties["Downstream"].Properties!["Channels"].Items!;
        items["FrequencyHz"] = items["FrequencyHz"] with { Source = "downstream" };
        var draft = CreateDraft(CreateDownstreamSources(), properties);

        // Act
        var saved = draft.Entries.ToProperties()!["Downstream"].Properties!["Channels"];

        // Assert
        Assert.Equal("downstream", saved.Source);
        Assert.Equal(new VirtualProperty { Json = "$.frequency", DataType = VirtualDataType.Number }, saved.Items!["FrequencyHz"]);
    }
}
