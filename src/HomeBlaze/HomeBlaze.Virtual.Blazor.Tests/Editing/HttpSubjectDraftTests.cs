using HomeBlaze.Services;
using HomeBlaze.Virtual.Blazor.Editing;
using HomeBlaze.Virtual.Model;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;

namespace HomeBlaze.Virtual.Blazor.Tests.Editing;

public class HttpSubjectDraftTests
{
    private readonly SubjectPathResolver _resolver = new(InterceptorSubjectContext.Create(), () => null);
    private readonly HttpSubject _subject;

    public HttpSubjectDraftTests()
    {
        _subject = new HttpSubject(_resolver, NullLogger<HttpSubject>.Instance);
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

    [Fact]
    public void WhenAPropertyIsAddedWithOneSource_ThenItIsAJsonEntryOfThatSource()
    {
        // Arrange
        var draft = CreateDraft(new Dictionary<string, HttpSource> { ["meter"] = new() { Url = "http://meter.local" } }, null);

        // Act
        var entry = draft.Entries.AddProperty(null);

        // Assert
        Assert.Equal(VirtualEntryKind.Json, entry.Kind);
        Assert.Same(draft.Sources[0], entry.Source);
    }

    [Fact]
    public void WhenAPropertyIsAddedWithoutSources_ThenItIsAnExpression()
    {
        // Arrange
        var draft = CreateDraft(null, null);

        // Act
        var entry = draft.Entries.AddProperty(null);

        // Assert
        Assert.Equal(VirtualEntryKind.Expression, entry.Kind);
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
    public void WhenTwoSourcesHaveOneName_ThenBothHaveAnIssue()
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
        Assert.Equal("The name is used by another source.", issues[first]);
        Assert.Equal("The name is used by another source.", issues[second]);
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
        Assert.Equal("The URL must be an absolute http or https URL.", issueWithoutUrl);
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
        Assert.Equal("The interval must be at least 1 second.", draft.ValidateSources()[draft.Sources[0]]);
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
}
