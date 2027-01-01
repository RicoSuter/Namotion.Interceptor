using System.Text.Json;
using Bunit;
using HomeBlaze.Components.Abstractions.Access;
using HomeBlaze.Virtual.Http;
using HomeBlaze.Virtual.Model;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.Logging.Abstractions;

namespace HomeBlaze.Virtual.Components.Tests;

public class HttpSubjectEditComponentTests : IAsyncLifetime
{
    private const string Url = "http://meter.local/status";
    private const string Answer = """{"meter":{"power":57},"channels":[{"snr":40},{"snr":38}],"note":"<b>bold</b>"}""";
    private const string ModemAnswer = """{"channels":[{"channelId":15,"snr":40,"levels":[3,7]},{"channelId":1,"snr":38,"levels":[2]}]}""";

    private readonly EditorTestContext _context = new();
    private readonly HttpSubject _subject;
    private readonly List<(HttpSource Source, CancellationToken CancellationToken)> _fetches = [];

    public HttpSubjectEditComponentTests()
    {
        _subject = new HttpSubject(_context.Resolver, _context.Authorization, NullLogger<HttpSubject>.Instance);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync() => _context.DisposeAsync().AsTask();

    private IRenderedComponent<HttpSubjectEditComponent> Render(Func<HttpSource, CancellationToken, Task<HttpSourceAnswer>>? fetch = null)
    {
        var editor = _context.Render<HttpSubjectEditComponent>(_subject);
        editor.Instance.Fetch = (source, cancellationToken) =>
        {
            _fetches.Add((source, cancellationToken));
            return fetch?.Invoke(source, cancellationToken) ?? Task.FromResult(new HttpSourceAnswer(JsonElement.Parse(Answer)));
        };
        return editor;
    }

    private void UseMeter(params (string Name, VirtualProperty Property)[] properties)
    {
        _subject.Sources = new Dictionary<string, HttpSource> { ["meter"] = new() { Url = Url } };
        _subject.Properties = properties.Length == 0 ? null : properties.ToDictionary(entry => entry.Name, entry => entry.Property);
    }

    private static VirtualProperty Json(string query) => new() { Json = query, Source = "meter", DataType = VirtualDataType.Number, State = new VirtualState() };

    [Fact]
    public async Task WhenASourceAndAJsonEntryAreAddedAndSaved_ThenTheSubjectReadsThem()
    {
        // Arrange
        var editor = Render();

        // Act
        await editor.ShowTabAsync("sources");
        await editor.Find("[data-testid=http-add-source]").ClickAsync();
        await editor.Find("[data-testid=http-source-url]").InputAsync(Url);
        await editor.ShowTabAsync("properties");
        await editor.Find("[data-testid=virtual-add-property]").ClickAsync();
        await editor.Find("[data-testid=http-json-query]").InputAsync("$.meter.power");
        var isValid = editor.Instance.IsValid;
        await editor.SaveAsync();

        // Assert
        Assert.True(isValid);
        Assert.Equal(new HttpSource { Url = Url }, _subject.Sources!["Source"]);
        var property = _subject.Properties!["Property"];
        Assert.Equal("$.meter.power", property.Json);
        Assert.Null(property.Aggregate);
        Assert.Equal("Source", property.Source);
        Assert.False(editor.Instance.IsDirty);
    }

    [Fact]
    public async Task WhenTheEditorIsSavedWithAnInvalidSource_ThenItThrowsAndShowsTheIssueAndTheSubjectIsUnchanged()
    {
        // Arrange
        UseMeter();
        var sources = _subject.Sources;
        var editor = Render();
        await editor.ShowTabAsync("sources");
        await editor.Find("[data-testid=http-add-source]").ClickAsync();
        var isValid = editor.Instance.IsValid;

        // Act
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => editor.SaveAsync());

        // Assert
        Assert.False(isValid);
        Assert.Equal("Fix the errors listed in the editor before saving.", exception.Message);
        Assert.Same(sources, _subject.Sources);
        Assert.True(editor.Instance.IsDirty);
        Assert.Equal("The URL must be an absolute http or https URL.", editor.GetFieldError("http-source-url"));
        Assert.Null(editor.GetFieldError("http-source-name"));
        Assert.Empty(editor.FindAll(".virtual-detail-column .mud-alert"));
    }

    [Fact]
    public async Task WhenASourceIsFetched_ThenItsAnswerIsShownAsText()
    {
        // Arrange
        UseMeter();
        var editor = Render();
        await editor.ShowTabAsync("sources");

        // Act
        await editor.Find("[data-testid=http-fetch]").ClickAsync();

        // Assert
        var answer = editor.Find("[data-testid=http-answer]");
        Assert.Equal("region", answer.GetAttribute("role"));
        Assert.Equal("Answer of the source", answer.GetAttribute("aria-label"));
        Assert.Contains("\"note\": \"<b>bold</b>\"", answer.TextContent);
        Assert.Empty(answer.QuerySelectorAll("b"));
        Assert.Equal(new HttpSource { Url = Url }, Assert.Single(_fetches).Source);
    }

    [Fact]
    public async Task WhenQueriesAreTyped_ThenThePreviewShowsTheValueNoValueOrTheError()
    {
        // Arrange
        UseMeter(("Power", Json("$.meter.power")));
        var editor = Render();
        await editor.ShowTabAsync("properties");
        await editor.SelectEntryAsync("Power");
        await editor.Find("[data-testid=http-fetch]").ClickAsync();
        var query = editor.Find("[data-testid=http-json-query]");

        // Act
        var value = editor.Find("[data-testid=http-json-value]").TextContent;
        await query.InputAsync("$.meter.missing");
        var missing = editor.Find("[data-testid=http-json-value]").TextContent;
        await editor.Find("[data-testid=http-json-query]").InputAsync("$.meter.[");

        // Assert
        Assert.Equal("Value: 57", value);
        Assert.Equal("Value: No value", missing);
        Assert.Empty(editor.FindAll("[data-testid=http-json-value]"));
        HttpSourcePreview.TryEvaluate(new HttpSourceAnswer(JsonElement.Parse(Answer)), "$.meter.[", null, VirtualDataType.Number, out var expected);
        var error = editor.Find("[data-testid=http-json-error]");
        Assert.Equal(expected, error.TextContent);
        Assert.Contains("mud-error-text", error.ClassList);
    }

    [Fact]
    public async Task WhenAQueryIsTypedAfterAFetch_ThenOnlyTheResultOfTheFetchIsAnnounced()
    {
        // Arrange
        UseMeter(("Power", Json("$.meter.power")));
        var editor = Render();
        await editor.ShowTabAsync("properties");
        await editor.SelectEntryAsync("Power");
        var status = editor.Find("[aria-live=polite][data-testid=http-fetch-status]").TextContent;
        await editor.Find("[data-testid=http-fetch]").ClickAsync();
        var fetched = editor.Find("[aria-live=polite][data-testid=http-fetch-status]").TextContent;

        // Act
        await editor.Find("[data-testid=http-json-query]").InputAsync("$.meter.missing");

        // Assert
        Assert.Equal(string.Empty, status);
        Assert.Equal("Value: 57", fetched);
        Assert.Equal("Value: No value", editor.Find("[data-testid=http-json-value]").TextContent);
        Assert.Equal("Value: 57", editor.Find("[aria-live=polite][data-testid=http-fetch-status]").TextContent);
        Assert.Empty(editor.FindAll(".http-value-text[aria-live]"));
    }

    [Fact]
    public async Task WhenTheFetchFails_ThenItsMessageIsShown()
    {
        // Arrange
        UseMeter();
        var editor = Render((_, _) => Task.FromResult(new HttpSourceAnswer("The server answered 500.")));
        await editor.ShowTabAsync("sources");

        // Act
        await editor.Find("[data-testid=http-fetch]").ClickAsync();

        // Assert
        Assert.Equal("The server answered 500.", editor.Find("[aria-live=polite] [data-testid=http-fetch-error]").TextContent);
        Assert.Empty(editor.FindAll("[data-testid=http-answer]"));
    }

    [Fact]
    public async Task WhenTheViewerLostAdministrationAfterTheEditorOpened_ThenFetchMakesNoRequestAndSaysWhy()
    {
        // Arrange
        UseMeter();
        var editor = Render();
        await editor.ShowTabAsync("sources");
        _context.Permissions.IsFullAdministrator = false;

        // Act
        await editor.Find("[data-testid=http-fetch]").ClickAsync();

        // Assert
        Assert.Empty(_fetches);
        Assert.Equal(AccessDeniedTexts.Invoke, editor.Find("[data-testid=http-fetch-error]").TextContent);
    }

    [Fact]
    public async Task WhenAJsonEntryIsSelectedBeforeAFetch_ThenItsValueLineOffersFetchAndNoAnswer()
    {
        // Arrange
        UseMeter(("Power", Json("$.meter.power")));
        var editor = Render();
        await editor.ShowTabAsync("properties");

        // Act
        await editor.SelectEntryAsync("Power");

        // Assert
        Assert.Equal("Value:", editor.Find("[data-testid=http-json-value]").TextContent);
        Assert.Equal("Fetch the answer of meter", editor.Find("[data-testid=http-fetch]").GetAttribute("aria-label"));
        Assert.Empty(editor.FindAll("[data-testid=virtual-detail-header] [data-testid=http-fetch]"));
        Assert.Empty(editor.FindAll("[data-testid=http-fetch-again]"));
        Assert.Empty(editor.FindAll(".virtual-detail-column .mud-divider"));
    }

    [Fact]
    public async Task WhenTheValueLineFetches_ThenItShowsTheValueWithFetchAgainAndTheSourcesTabShowsTheAnswer()
    {
        // Arrange
        UseMeter(("Power", Json("$.meter.power")));
        var editor = Render();
        await editor.ShowTabAsync("properties");
        await editor.SelectEntryAsync("Power");

        // Act
        await editor.Find("[data-testid=http-fetch]").ClickAsync();
        var value = editor.Find("[data-testid=http-json-value]").TextContent;
        var fetchAgainLabel = editor.Find("[data-testid=http-fetch-again]").GetAttribute("aria-label");
        var hasFetch = editor.FindAll("[data-testid=http-fetch]").Count > 0;
        var hasAnswer = editor.FindAll("[data-testid=http-answer]").Count > 0;
        await editor.ShowTabAsync("sources");

        // Assert
        Assert.Equal("Value: 57", value);
        Assert.Equal("Fetch again", fetchAgainLabel);
        Assert.False(hasFetch);
        Assert.False(hasAnswer);
        Assert.Contains("\"power\": 57", editor.Find("[data-testid=http-answer]").TextContent);
        Assert.Single(_fetches);
    }

    [Fact]
    public async Task WhenASourceIsFetchedOnTheSourcesTab_ThenTheValueLineOfAnItemEntryShowsTheValue()
    {
        // Arrange
        UseMeter(("Channels", Dictionary(("Snr", Item("$.snr")))));
        var editor = Render((_, _) => Task.FromResult(new HttpSourceAnswer(JsonElement.Parse(ModemAnswer))));
        await editor.ShowTabAsync("sources");

        // Act
        await editor.Find("[data-testid=http-fetch]").ClickAsync();
        await editor.ShowTabAsync("properties");
        await editor.Find("[data-testid='virtual-entry-Channels[*]/Snr'] > .mud-treeview-item-content").ClickAsync();

        // Assert
        Assert.Equal("Value: 40", editor.Find("[data-testid=http-json-value]").TextContent);
        Assert.NotNull(editor.Find("[data-testid=http-fetch-again]"));
        Assert.Empty(editor.FindAll("[data-testid=http-answer]"));
    }

    [Fact]
    public async Task WhenTheValueLineIsFetching_ThenItShowsProgressAndThenTheErrorOfAFailedFetch()
    {
        // Arrange
        UseMeter(("Power", Json("$.meter.power")));
        var answer = new TaskCompletionSource<HttpSourceAnswer>(TaskCreationOptions.RunContinuationsAsynchronously);
        var editor = Render((_, _) => answer.Task);
        await editor.ShowTabAsync("properties");
        await editor.SelectEntryAsync("Power");

        // Act
        var fetch = editor.Find("[data-testid=http-fetch]").ClickAsync();
        var progress = editor.Find(".http-value-line [role=progressbar]").GetAttribute("aria-label");
        var hasFetch = editor.FindAll("[data-testid=http-fetch]").Count > 0;
        await editor.InvokeAsync(() => answer.SetResult(new HttpSourceAnswer("No answer within 10 seconds.")));
        await fetch;

        // Assert
        Assert.Equal("Reading the source", progress);
        Assert.False(hasFetch);
        var error = editor.Find("[data-testid=http-json-error]");
        Assert.Equal("Fetch failed: No answer within 10 seconds.", error.TextContent);
        Assert.Equal("Fetch failed: No answer within 10 seconds.", editor.Find("[aria-live=polite][data-testid=http-fetch-status]").TextContent);
        Assert.Contains("mud-error-text", error.ClassList);
        Assert.NotNull(editor.Find("[data-testid=http-fetch-again]"));
    }

    [Fact]
    public async Task WhenTheEditorIsDisposedDuringAFetch_ThenTheFetchIsCanceled()
    {
        // Arrange
        UseMeter();
        var answer = new TaskCompletionSource<HttpSourceAnswer>(TaskCreationOptions.RunContinuationsAsynchronously);
        var editor = Render((_, _) => answer.Task);
        await editor.ShowTabAsync("sources");
        var fetch = editor.Find("[data-testid=http-fetch]").ClickAsync();
        var cancellationToken = Assert.Single(_fetches).CancellationToken;
        Assert.Equal("Reading the source", editor.Find("[role=progressbar]").GetAttribute("aria-label"));

        // Act
        await _context.DisposeComponentsAsync();
        answer.SetResult(new HttpSourceAnswer(JsonElement.Parse(Answer)));
        await fetch;

        // Assert
        Assert.True(cancellationToken.IsCancellationRequested);
    }

    [Fact]
    public async Task WhenASourceIsFetchedAgainDuringAFetch_ThenTheFirstFetchIsCanceledAndOnlyTheSecondAnswerIsShown()
    {
        // Arrange
        UseMeter();
        var answers = new Queue<TaskCompletionSource<HttpSourceAnswer>>([new(), new()]);
        var pending = answers.ToArray();
        var editor = Render((_, _) => answers.Dequeue().Task);
        await editor.ShowTabAsync("sources");
        var firstFetch = editor.Find("[data-testid=http-fetch]").ClickAsync();

        // Act
        var secondFetch = editor.Find("[data-testid=http-fetch]").ClickAsync();
        await editor.InvokeAsync(() => pending[1].SetResult(new HttpSourceAnswer(JsonElement.Parse("""{"second":2}"""))));
        await editor.InvokeAsync(() => pending[0].SetResult(new HttpSourceAnswer(JsonElement.Parse("""{"first":1}"""))));
        await Task.WhenAll(firstFetch, secondFetch);

        // Assert
        Assert.True(_fetches[0].CancellationToken.IsCancellationRequested);
        Assert.False(_fetches[1].CancellationToken.IsCancellationRequested);
        Assert.Contains("second", editor.Find("[data-testid=http-answer]").TextContent);
    }

    [Fact]
    public async Task WhenTheUrlOfAFetchedSourceChanges_ThenItsAnswerIsDropped()
    {
        // Arrange
        UseMeter();
        var editor = Render();
        await editor.ShowTabAsync("sources");
        await editor.Find("[data-testid=http-fetch]").ClickAsync();
        var wasShown = editor.FindAll("[data-testid=http-answer]").Count == 1;

        // Act
        await editor.Find("[data-testid=http-source-url]").InputAsync("http://other.local/status");

        // Assert
        Assert.True(wasShown);
        Assert.Empty(editor.FindAll("[data-testid=http-answer]"));
    }

    [Fact]
    public async Task WhenAnIntervalIsEntered_ThenItIsSavedInSecondsAndEmptyIsTheDefault()
    {
        // Arrange
        UseMeter();
        var editor = Render();
        await editor.ShowTabAsync("sources");

        // Act
        await editor.Find("[data-testid=http-source-interval]").InputAsync("90");
        await editor.SaveAsync();
        var interval = _subject.Sources!["meter"].Interval;
        await editor.Find("[data-testid=http-source-interval]").InputAsync("");
        await editor.SaveAsync();

        // Assert
        Assert.Equal(TimeSpan.FromSeconds(90), interval);
        Assert.Null(_subject.Sources["meter"].Interval);
    }

    [Fact]
    public async Task WhenAPropertyOrAnAttributeIsSelected_ThenJsonIsOfferedForThePropertyOnly()
    {
        // Arrange
        var property = Json("$.meter.power") with
        {
            Attributes = new Dictionary<string, VirtualProperty> { ["Minimum"] = new() { Expression = "0", DataType = VirtualDataType.Number } }
        };
        UseMeter(("Power", property));
        var editor = Render();

        // Act
        await editor.ShowTabAsync("properties");
        await editor.SelectEntryAsync("Power");
        var isOfferedForProperty = editor.FindAll("[data-testid=virtual-source-json]").Count == 1;
        await editor.SelectEntryAsync("Power@Minimum");

        // Assert
        Assert.True(isOfferedForProperty);
        Assert.Empty(editor.FindAll("[data-testid=virtual-source-json]"));
    }

    [Fact]
    public async Task WhenAUsedSourceIsDeleted_ThenTheEntryReportsItAndTheEditorIsInvalid()
    {
        // Arrange
        UseMeter(("Power", Json("$.meter.power")));
        var editor = Render();
        await editor.ShowTabAsync("sources");

        // Act
        await editor.Find("[data-testid=http-source-delete]").ClickAsync();

        // Assert
        Assert.False(editor.Instance.IsValid);
        Assert.Contains((await _context.OpenProblemsAsync(editor)).Select(problem => problem.TextContent), text => text == "Power: There is no source named meter.");
    }

    [Fact]
    public async Task WhenASourceAndThenAnEntryAreSelected_ThenEachTabKeepsItsSelection()
    {
        // Arrange
        _subject.Sources = new Dictionary<string, HttpSource> { ["meter"] = new() { Url = Url }, ["modem"] = new() { Url = Url } };
        _subject.Properties = new Dictionary<string, VirtualProperty> { ["Power"] = Json("$.meter.power") };
        var editor = Render();
        await editor.ShowTabAsync("sources");
        await editor.Find("[data-testid=http-source-modem]").ClickAsync();

        // Act
        await editor.ShowTabAsync("properties");
        await editor.SelectEntryAsync("Power");
        var entryName = editor.Find("[data-testid=virtual-name]").GetAttribute("value");
        await editor.ShowTabAsync("sources");

        // Assert
        Assert.Equal("Power", entryName);
        Assert.Equal("modem", editor.Find("[data-testid=http-source-name]").GetAttribute("value"));
        Assert.Equal("true", editor.Find("[data-testid=http-source-modem]").GetAttribute("aria-selected"));
    }

    [Fact]
    public async Task WhenTheEditorOpens_ThenTheFirstSourceIsSelected()
    {
        // Arrange
        _subject.Sources = new Dictionary<string, HttpSource> { ["meter"] = new() { Url = Url }, ["modem"] = new() { Url = Url } };
        var editor = Render();

        // Act
        await editor.ShowTabAsync("sources");

        // Assert
        Assert.Equal("meter", editor.Find("[data-testid=http-source-name]").GetAttribute("value"));
    }

    [Fact]
    public async Task WhenTheSelectedSourceIsDeleted_ThenTheFirstRemainingSourceIsSelected()
    {
        // Arrange
        _subject.Sources = new Dictionary<string, HttpSource> { ["meter"] = new() { Url = Url }, ["modem"] = new() { Url = Url } };
        var editor = Render();
        await editor.ShowTabAsync("sources");

        // Act
        await editor.Find("[data-testid=http-source-delete]").ClickAsync();

        // Assert
        Assert.Equal("modem", editor.Find("[data-testid=http-source-name]").GetAttribute("value"));
    }

    [Fact]
    public async Task WhenAJsonAttributeIsSelected_ThenItsIssueIsShownWithoutJsonFields()
    {
        // Arrange
        var property = Json("$.meter.power") with
        {
            Attributes = new Dictionary<string, VirtualProperty> { ["Maximum"] = Json("$.meter.maximum") with { State = null } }
        };
        UseMeter(("Power", property));
        var editor = Render();

        // Act
        await editor.ShowTabAsync("properties");
        await editor.SelectEntryAsync("Power@Maximum");

        // Assert
        Assert.Empty(editor.FindAll("[data-testid=http-json-query]"));
        Assert.Equal("An attribute cannot be a JSON entry.", editor.Find("[data-testid=virtual-kind-error]").TextContent.Trim());
        Assert.Null(editor.GetFieldError("virtual-name"));
    }

    [Fact]
    public async Task WhenASourceHasAnIssue_ThenTheListOfIssuesLinksToIt()
    {
        // Arrange
        _subject.Sources = new Dictionary<string, HttpSource> { ["meter"] = new() { Url = Url }, ["modem"] = new() { Url = "ftp://modem.local/status" } };
        var editor = Render();
        var link = (await _context.OpenProblemsAsync(editor)).Single(element => element.TextContent.StartsWith("Source modem:"));
        var text = link.TextContent;

        // Act
        await link.ClickAsync();

        // Assert
        Assert.Equal("Source modem: The URL must be an absolute http or https URL.", text);
        Assert.Equal("modem", editor.Find("[data-testid=http-source-name]").GetAttribute("value"));
    }

    [Fact]
    public async Task WhenASourceHasNoName_ThenTheListOfIssuesSaysSo()
    {
        // Arrange
        _subject.Sources = new Dictionary<string, HttpSource> { [""] = new() { Url = Url } };
        var editor = Render();

        // Act
        var problems = await _context.OpenProblemsAsync(editor);

        // Assert
        Assert.Contains(problems, element => element.TextContent.StartsWith("Source (no name): "));
    }

    [Fact]
    public async Task WhenAnIssueOfAnEntryIsClicked_ThenThePropertiesTabShowsTheEntry()
    {
        // Arrange
        UseMeter(("Power", Json("$.meter.[")));
        var editor = Render();
        var problem = (await _context.OpenProblemsAsync(editor)).Single(element => element.TextContent.StartsWith("Power:"));

        // Act
        await problem.ClickAsync();

        // Assert
        Assert.Equal("Power", editor.Find("[data-testid=virtual-name]").GetAttribute("value"));
    }

    [Fact]
    public void WhenOnlySourcesHaveIssues_ThenOnlyTheSourcesTabHasTheirCount()
    {
        // Arrange
        _subject.Sources = new Dictionary<string, HttpSource>
        {
            ["modem"] = new() { Url = "ftp://modem.local/status" },
            ["meter"] = new() { Url = "ftp://meter.local/status" }
        };

        // Act
        var editor = Render();

        // Assert
        Assert.Equal(("2", "Sources, 2 problems"), editor.GetTabProblems("sources"));
        Assert.Equal(((string?)null, (string?)null), editor.GetTabProblems("properties"));
    }

    [Fact]
    public async Task WhenTwoSourcesGetOneName_ThenTheNameFieldShowsTheIssueInPlaceOfItsHelperText()
    {
        // Arrange
        _subject.Sources = new Dictionary<string, HttpSource> { ["meter"] = new() { Url = Url }, ["modem"] = new() { Url = Url } };
        var editor = Render();
        await editor.ShowTabAsync("sources");
        await editor.Find("[data-testid=http-source-modem]").ClickAsync();
        var helperText = editor.Find("[data-testid=http-source-name]").Closest(".mud-input-control")!.QuerySelector(".mud-input-helper-text")!.TextContent.Trim();

        // Act
        await editor.Find("[data-testid=http-source-name]").InputAsync("meter");

        // Assert
        Assert.Equal("JSON properties name the source they read.", helperText);
        Assert.Equal("The name is used by another source.", editor.GetFieldError("http-source-name"));
        Assert.Null(editor.GetFieldError("http-source-url"));
        Assert.Equal(("2", "Sources, 2 problems"), editor.GetTabProblems("sources"));
    }

    [Fact]
    public async Task WhenTheIntervalOfASourceIsTooShort_ThenTheIntervalFieldShowsTheIssue()
    {
        // Arrange
        UseMeter();
        var editor = Render();
        await editor.ShowTabAsync("sources");

        // Act
        await editor.Find("[data-testid=http-source-interval]").InputAsync("0.5");

        // Assert
        Assert.Equal("The interval must be at least 1 second.", editor.GetFieldError("http-source-interval"));
    }

    [Fact]
    public async Task WhenAJsonEntryHasNoSource_ThenTheSourceFieldShowsTheIssue()
    {
        // Arrange
        UseMeter(("Power", new VirtualProperty { Json = "$.power", DataType = VirtualDataType.Number }));
        var editor = Render();
        await editor.ShowTabAsync("properties");

        // Act
        await editor.SelectEntryAsync("Power");

        // Assert
        Assert.Equal("A JSON entry needs a source.", editor.GetFieldError("http-json-source"));
        Assert.Null(editor.GetFieldError("http-json-query"));
        Assert.Null(editor.GetFieldError("virtual-name"));
    }

    [Fact]
    public async Task WhenTheKeyOfADictionaryDoesNotParse_ThenTheKeyFieldShowsTheIssueAndNotTheQueryField()
    {
        // Arrange
        UseMeter(("Channels", Dictionary(("Snr", Item("$.snr")))));
        var editor = Render();
        await editor.ShowTabAsync("properties");
        await editor.SelectEntryAsync("Channels");

        // Act
        await editor.Find("[data-testid=http-dictionary-key]").InputAsync("$.channelId[");

        // Assert
        var keyError = editor.GetFieldError("http-dictionary-key");
        Assert.NotNull(keyError);
        Assert.DoesNotContain("Key", keyError);
        Assert.Null(editor.GetFieldError("http-json-query"));
        Assert.Contains((await _context.OpenProblemsAsync(editor)).Select(problem => problem.TextContent), text => text == "Channels (key): " + keyError);
    }

    [Fact]
    public async Task WhenAKeyIsTypedIntoANewDictionary_ThenTheIssueOfTheQueryStaysAtTheQuery()
    {
        // Arrange
        UseMeter();
        var editor = Render();
        await editor.ShowTabAsync("properties");
        await editor.Find("[data-testid=virtual-add-dictionary]").ClickAsync();
        var queryErrorBefore = editor.GetFieldError("http-json-query");
        var keyErrorBefore = editor.GetFieldError("http-dictionary-key");

        // Act
        await editor.Find("[data-testid=http-dictionary-key]").InputAsync("$");

        // Assert
        Assert.Equal("The query is empty.", queryErrorBefore);
        Assert.Null(keyErrorBefore);
        Assert.Equal("The query is empty.", editor.GetFieldError("http-json-query"));
        Assert.Null(editor.GetFieldError("http-dictionary-key"));
        Assert.Null(editor.GetFieldError("virtual-name"));
    }

    [Fact]
    public async Task WhenTheQueryOfANewDictionaryBecomesValid_ThenTheIssueOfTheKeyShowsBelowIt()
    {
        // Arrange
        UseMeter();
        var editor = Render();
        await editor.ShowTabAsync("properties");
        await editor.Find("[data-testid=virtual-add-dictionary]").ClickAsync();

        // Act
        await editor.Find("[data-testid=http-json-query]").InputAsync("$.channels[*]");

        // Assert
        Assert.Null(editor.GetFieldError("http-json-query"));
        Assert.Equal("A dictionary needs a key.", editor.GetFieldError("http-dictionary-key"));
    }

    [Fact]
    public async Task WhenADictionaryWithoutItemEntriesIsEdited_ThenItsIssueStaysAtTheName()
    {
        // Arrange
        UseMeter(("Channels", Dictionary()));
        var editor = Render();
        await editor.ShowTabAsync("properties");
        await editor.SelectEntryAsync("Channels");
        var nameErrorBefore = editor.GetFieldError("virtual-name");

        // Act
        await editor.Find("[data-testid=http-json-query]").InputAsync("$.channels");
        await editor.Find("[data-testid=http-dictionary-key]").InputAsync("$.channelId[");

        // Assert
        Assert.Equal("A dictionary needs at least one item entry.", nameErrorBefore);
        Assert.Equal(nameErrorBefore, editor.GetFieldError("virtual-name"));
        Assert.Null(editor.GetFieldError("http-json-query"));
        Assert.Null(editor.GetFieldError("http-dictionary-key"));
    }

    [Fact]
    public async Task WhenAnAggregateIsChosenForASingularQuery_ThenTheAggregateShowsTheIssueAndNotTheQuery()
    {
        // Arrange
        UseMeter(("Power", Json("$.meter.power")));
        var editor = Render();
        await editor.ShowTabAsync("properties");
        await editor.SelectEntryAsync("Power");

        // Act
        await ChooseAggregateAsync(editor, "Maximum");

        // Assert
        Assert.Null(editor.GetFieldError("http-json-query"));
        Assert.Equal("The aggregate needs a query that selects several values, such as $.channels[*].power.", editor.GetFieldError("virtual-aggregate"));
    }

    [Fact]
    public async Task WhenAnotherEntryIsSelected_ThenItsFieldsShowItsOwnIssues()
    {
        // Arrange
        UseMeter(("A", Json(" ")), ("B", Json("$.meter.power") with { Source = "other" }));
        var editor = Render();
        await editor.ShowTabAsync("properties");
        await editor.SelectEntryAsync("A");
        var queryErrorOfA = editor.GetFieldError("http-json-query");

        // Act
        await editor.SelectEntryAsync("B");

        // Assert
        Assert.Equal("The query is empty.", queryErrorOfA);
        Assert.Null(editor.GetFieldError("http-json-query"));
        Assert.Equal("There is no source named other.", editor.GetFieldError("http-json-source"));
    }

    [Fact]
    public async Task WhenAnEntryHasTwoIssuesAtItsName_ThenTheNameShowsBoth()
    {
        // Arrange
        UseMeter(("Title", Json("$.meter.power")));
        var editor = Render();
        await editor.ShowTabAsync("properties");
        await editor.Find("[data-testid=virtual-add-property]").ClickAsync();

        // Act
        await editor.Find("[data-testid=virtual-name]").InputAsync("Title");

        // Assert
        var nameError = editor.GetFieldError("virtual-name");
        Assert.Contains("The name is used twice at this level.", nameError);
        Assert.Contains("The name Title is taken by a property of the HTTP subject.", nameError);
    }

    [Fact]
    public async Task WhenAnAggregateDoesNotFitTheDataType_ThenTheDataTypeFieldShowsTheIssue()
    {
        // Arrange
        UseMeter(("Count", new VirtualProperty
        {
            Json = "$.channels[*]", Source = "meter", Aggregate = VirtualAggregate.Count, DataType = VirtualDataType.Text
        }));
        var editor = Render();
        await editor.ShowTabAsync("properties");

        // Act
        await editor.SelectEntryAsync("Count");

        // Assert
        Assert.Equal("The aggregate Count needs the data type Number.", editor.GetFieldError("virtual-data-type"));
        Assert.Null(editor.GetFieldError("virtual-aggregate"));
    }

    // Opens the select of the aggregate and clicks the choice with the text, as a user does.
    private async Task ChooseAggregateAsync(IRenderedComponent<HttpSubjectEditComponent> editor, string text)
    {
        await editor.Find("[data-testid=virtual-aggregate]").Closest(".mud-select")!.MouseDownAsync(new MouseEventArgs());
        await _context.ChooseAsync(text);
    }

    [Fact]
    public async Task WhenAnAggregateIsChosen_ThenTheEntrySavesIt()
    {
        // Arrange
        UseMeter(("Snr", Json("$.channels[*].snr")));
        var editor = Render();
        await editor.ShowTabAsync("properties");
        await editor.SelectEntryAsync("Snr");
        await editor.Find("[data-testid=http-fetch]").ClickAsync();
        var errorWithoutAggregate = editor.Find("[data-testid=http-json-error]").TextContent;

        // Act
        await ChooseAggregateAsync(editor, "Maximum");
        var preview = editor.Find("[data-testid=http-json-value]").TextContent;
        await editor.SaveAsync();

        // Assert
        Assert.Equal("The query finds 2 values; set aggregate to combine them.", errorWithoutAggregate);
        Assert.Equal("Value: 40", preview);
        Assert.Equal(Json("$.channels[*].snr") with { Aggregate = VirtualAggregate.Maximum }, _subject.Properties!["Snr"]);
    }

    [Fact]
    public async Task WhenTheAggregateIsNone_ThenTheEntrySavesNoAggregate()
    {
        // Arrange
        UseMeter(("Snr", Json("$.channels[*].snr") with { Aggregate = VirtualAggregate.Maximum }));
        var editor = Render();
        await editor.ShowTabAsync("properties");
        await editor.SelectEntryAsync("Snr");

        // Act
        await ChooseAggregateAsync(editor, "None");
        await editor.Find("[data-testid=http-json-query]").InputAsync("$.channels[0].snr");
        await editor.SaveAsync();

        // Assert
        Assert.Equal(Json("$.channels[0].snr"), _subject.Properties!["Snr"]);
    }

    private static VirtualProperty Dictionary(params (string Name, VirtualProperty Item)[] items) => new()
    {
        Json = "$.channels[*]",
        Source = "meter",
        Key = "$.channelId",
        Items = items.ToDictionary(item => item.Name, item => item.Item)
    };

    private static VirtualProperty Item(string query) => new() { Json = query, DataType = VirtualDataType.Number };

    // An entry with an issue at each field the editor can show, and at fields it does not show for the entry.
    public static TheoryData<VirtualProperty, string> EntriesWithAnIssue() => new()
    {
        { Json(" "), "E" },
        { Json("$.meter.power") with { Source = null }, "E" },
        { Json("$.meter.power") with { Aggregate = VirtualAggregate.Maximum }, "E" },
        { Json("$.channels[*]") with { Aggregate = VirtualAggregate.Count, DataType = VirtualDataType.Text }, "E" },
        { Json("$.meter.power") with { DataType = null }, "E" },
        { new VirtualProperty { Expression = " ", DataType = VirtualDataType.Number }, "E" },
        { new VirtualProperty { Path = " ", DataType = VirtualDataType.Number }, "E" },
        { Dictionary(), "E" },
        { Dictionary(("Snr", Item("$.snr"))) with { Source = null }, "E" },
        { Dictionary(("Snr", Item("$.snr"))) with { Json = "$.channels" }, "E" },
        { Dictionary(("Snr", Item("$.snr"))) with { Key = " " }, "E" },
        { Dictionary(("Snr", Item("$.snr"))) with { Key = "$.ids[*]" }, "E" },
        { Dictionary(("Snr", Item("$.snr["))), "E[*]/Snr" },
        { Dictionary(("Snr", Item("$.snr") with { Aggregate = VirtualAggregate.Maximum })), "E[*]/Snr" },
        { Dictionary(("Snr", Item("$.snr") with { DataType = null })), "E[*]/Snr" },
        { Dictionary(("Title", Item("$.title"))), "E[*]/Title" },
        { Json("$.meter.power") with { Attributes = new Dictionary<string, VirtualProperty> { ["Max"] = Json("$.max") with { State = null } } }, "E@Max" },
        { Json("$.meter.power") with { Attributes = new Dictionary<string, VirtualProperty> { ["Max"] = new() { Expression = "(", DataType = VirtualDataType.Number } } }, "E@Max" },
        { new VirtualProperty { Properties = new Dictionary<string, VirtualProperty> { ["Title"] = Json("$.title") } }, "E/Title" },
        { new VirtualProperty { Properties = new Dictionary<string, VirtualProperty> { ["A"] = Json(" ") } }, "E/A" }
    };

    // The editor decides apart from the razor which field shows an issue, so this fails when the two drift apart.
    [Theory]
    [MemberData(nameof(EntriesWithAnIssue))]
    public async Task WhenAnEntryWithAnIssueIsSelected_ThenEachOfItsIssuesShowsAtExactlyOneField(VirtualProperty property, string path)
    {
        // Arrange
        UseMeter(("E", property));
        var editor = Render();
        await editor.ShowTabAsync("properties");

        // Act
        await editor.SelectEntryAsync(path);
        var fieldErrors = editor.FindAll(".virtual-detail-column .mud-input-helper-text.mud-input-error, .virtual-detail-column [data-testid=virtual-expression-error]")
            .Select(error => error.TextContent.Trim())
            .ToList();
        var problems = (await _context.OpenProblemsAsync(editor)).Select(problem => problem.TextContent.Trim()).ToList();

        // Assert
        var messages = problems
            .Where(problem => problem.StartsWith(path + ": ", StringComparison.Ordinal) || problem.StartsWith(path + " (key): ", StringComparison.Ordinal))
            .Select(problem => problem[(problem.IndexOf(": ", StringComparison.Ordinal) + 2)..])
            .ToList();
        Assert.NotEmpty(messages);
        Assert.All(messages, message => Assert.Single(fieldErrors, error => error.Contains(message, StringComparison.Ordinal)));
    }

    [Fact]
    public async Task WhenADictionaryIsAddedFetchedAndSaved_ThenTheSubjectHasTheDictionary()
    {
        // Arrange
        var editor = Render((_, _) => Task.FromResult(new HttpSourceAnswer(JsonElement.Parse(ModemAnswer))));
        await editor.ShowTabAsync("sources");
        await editor.Find("[data-testid=http-add-source]").ClickAsync();
        await editor.Find("[data-testid=http-source-url]").InputAsync(Url);

        // Act
        await editor.ShowTabAsync("properties");
        await editor.Find("[data-testid=virtual-add-dictionary]").ClickAsync();
        var addTarget = editor.Find("[data-testid=virtual-add-target]").TextContent;
        var hasAggregate = editor.FindAll("[data-testid=virtual-aggregate]").Count > 0;
        await editor.Find("[data-testid=http-json-query]").InputAsync("$.channels[*]");
        await editor.Find("[data-testid=http-dictionary-key]").InputAsync("$.channelId");
        await editor.Find("[data-testid=http-fetch]").ClickAsync();
        var dictionaryPreview = editor.Find("[data-testid=http-dictionary-preview]").TextContent;
        await editor.Find("[data-testid='virtual-entry-Dictionary[*]/Value'] > .mud-treeview-item-content").ClickAsync();
        var hasItemSourceSelect = editor.FindAll("[data-testid=http-json-source]").Count > 0;
        await editor.Find("[data-testid=http-json-query]").InputAsync("$.snr");
        var itemPreview = editor.Find("[data-testid=http-json-value]").TextContent;
        var isValid = editor.Instance.IsValid;
        await editor.SaveAsync();

        // Assert
        Assert.Equal("New properties go into the items of Dictionary, subjects and dictionaries into the subject", addTarget);
        Assert.False(hasAggregate);
        Assert.Equal("2 items: 15, 1", dictionaryPreview);
        Assert.False(hasItemSourceSelect);
        Assert.Equal("Value: 40", itemPreview);
        Assert.True(isValid);
        var dictionary = _subject.Properties!["Dictionary"];
        Assert.Equal("$.channels[*]", dictionary.Json);
        Assert.Equal("Source", dictionary.Source);
        Assert.Equal("$.channelId", dictionary.Key);
        var (itemName, item) = Assert.Single(dictionary.Items!);
        Assert.Equal("Value", itemName);
        Assert.Equal("$.snr", item.Json);
        Assert.Null(item.Source);
    }

    [Fact]
    public async Task WhenAnAggregateIsChosenForAnItemEntry_ThenThePreviewCombinesTheValuesOfTheFirstItem()
    {
        // Arrange
        UseMeter(("Channels", Dictionary(("Level", Item("$.levels[*]")))));
        var editor = Render((_, _) => Task.FromResult(new HttpSourceAnswer(JsonElement.Parse(ModemAnswer))));
        await editor.ShowTabAsync("properties");
        await editor.Find("[data-testid='virtual-entry-Channels[*]/Level'] > .mud-treeview-item-content").ClickAsync();
        await editor.Find("[data-testid=http-fetch]").ClickAsync();
        var errorWithoutAggregate = editor.Find("[data-testid=http-json-error]").TextContent;

        // Act
        await ChooseAggregateAsync(editor, "Maximum");
        var preview = editor.Find("[data-testid=http-json-value]").TextContent;
        await editor.SaveAsync();

        // Assert
        Assert.Equal("The query finds 2 values; set aggregate to combine them.", errorWithoutAggregate);
        Assert.Equal("Value: 7", preview);
        Assert.Equal(Item("$.levels[*]") with { Aggregate = VirtualAggregate.Maximum }, _subject.Properties!["Channels"].Items!["Level"]);
    }

    [Fact]
    public async Task WhenTheKeyOfADictionaryIsNotAValidQuery_ThenThePreviewShowsTheError()
    {
        // Arrange
        UseMeter(("Channels", Dictionary(("Snr", Item("$.snr")))));
        var editor = Render((_, _) => Task.FromResult(new HttpSourceAnswer(JsonElement.Parse(ModemAnswer))));
        await editor.ShowTabAsync("properties");
        await editor.SelectEntryAsync("Channels");
        await editor.Find("[data-testid=http-fetch]").ClickAsync();
        var preview = editor.Find("[data-testid=http-dictionary-preview]").TextContent;

        // Act
        await editor.Find("[data-testid=http-dictionary-key]").InputAsync("$.channelId[");

        // Assert
        Assert.Equal("2 items: 15, 1", preview);
        Assert.Empty(editor.FindAll("[data-testid=http-dictionary-preview]"));
        Assert.StartsWith("Key: ", editor.Find("[data-testid=http-json-error]").TextContent);
    }

    [Fact]
    public async Task WhenAnItemEntryHasAnIssue_ThenItsRowShowsIt()
    {
        // Arrange
        UseMeter(("Channels", Dictionary(("Snr", Item("$.snr[")))));

        // Act
        var editor = Render();
        await editor.ShowTabAsync("properties");
        await editor.Find("[data-testid='virtual-entry-Channels[*]/Snr'] > .mud-treeview-item-content").ClickAsync();

        // Assert
        Assert.False(editor.Instance.IsValid);
        Assert.Contains((await _context.OpenProblemsAsync(editor)).Select(problem => problem.TextContent), text => text.StartsWith("Channels[*]/Snr: "));
        Assert.NotEmpty(editor.FindAll("[data-testid='virtual-entry-Channels[*]/Snr'] > .mud-treeview-item-content [role=img][aria-label='Has problems'] .mud-error-text"));
        Assert.Empty(editor.FindAll("[data-testid=virtual-entry-Channels] > .mud-treeview-item-content .mud-error-text"));
        Assert.NotNull(editor.GetFieldError("http-json-query"));
        Assert.Empty(editor.FindAll(".virtual-detail-column .mud-alert"));
    }

    [Fact]
    public async Task WhenAnItemEntryIsSelected_ThenOnlyExpressionAndJsonAreOffered()
    {
        // Arrange
        UseMeter(("Channels", Dictionary(("Snr", Item("$.snr")))));
        var editor = Render();

        // Act
        await editor.ShowTabAsync("properties");
        await editor.Find("[data-testid='virtual-entry-Channels[*]/Snr'] > .mud-treeview-item-content").ClickAsync();

        // Assert
        var kinds = editor.FindAll("[data-testid=virtual-source] .mud-toggle-item").Select(item => item.TextContent.Trim());
        Assert.Equal(["Expression", "JSON"], kinds);
        var captions = editor.FindAll(".virtual-detail-column .mud-typography-caption")
            .Select(caption => string.Join(' ', caption.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));
        Assert.Contains("A JSONPath query on one item of the dictionary, where $ is the item, such as $.snr.", captions);
    }

    [Theory]
    [InlineData("Channels", "Channels", "Dictionary")]
    [InlineData("Channels[*]/Snr", "Snr", "Property of each item in Channels")]
    [InlineData("Upstream", "Upstream", "Nested subject")]
    [InlineData("Upstream/Lines", "Lines", "Dictionary in Upstream")]
    [InlineData("Upstream/Power", "Power", "Property in Upstream")]
    public async Task WhenAnEntryIsSelected_ThenTheHeaderShowsItsNameAndWhatItIsAndWhereItSits(string path, string title, string kind)
    {
        // Arrange
        UseMeter(
            ("Channels", Dictionary(("Snr", Item("$.snr")))),
            ("Upstream", new VirtualProperty
            {
                Properties = new Dictionary<string, VirtualProperty>
                {
                    ["Lines"] = Dictionary(("Level", Item("$.level"))),
                    ["Power"] = Json("$.meter.power")
                }
            }));
        var editor = Render();
        await editor.ShowTabAsync("properties");

        // Act
        await editor.SelectEntryAsync(path);

        // Assert
        Assert.Equal(title, editor.Find("[data-testid=virtual-detail-title]").TextContent);
        Assert.Equal(kind, editor.Find("[data-testid=virtual-detail-kind]").TextContent);
    }

    [Fact]
    public async Task WhenTheRootIsSelected_ThenTheHeaderNamesTheHttpSubject()
    {
        // Arrange
        UseMeter();
        var editor = Render();

        // Act
        await editor.ShowTabAsync("properties");

        // Assert
        Assert.Equal("Subject", editor.Find("[data-testid=virtual-detail-title]").TextContent);
        Assert.Equal("HTTP subject", editor.Find("[data-testid=virtual-detail-kind]").TextContent);
    }

    [Fact]
    public async Task WhenTheNameOfASourceIsTyped_ThenItsHeaderFollowsIt()
    {
        // Arrange
        UseMeter();
        var editor = Render();
        await editor.ShowTabAsync("sources");
        var initialTitle = editor.Find("[data-testid=http-source-title]").TextContent;

        // Act
        await editor.Find("[data-testid=http-source-name]").InputAsync("modem");

        // Assert
        Assert.Equal("meter", initialTitle);
        Assert.Equal("modem", editor.Find("[data-testid=http-source-title]").TextContent);
        Assert.Equal("Source", editor.Find("[data-testid=http-source-kind]").TextContent);
        Assert.NotNull(editor.Find("[data-testid=http-source-header] [data-testid=http-source-delete]"));
    }
}
