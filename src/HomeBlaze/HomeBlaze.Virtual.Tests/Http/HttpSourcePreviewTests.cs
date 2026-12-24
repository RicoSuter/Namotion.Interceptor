using System.Net;
using System.Text;
using System.Text.Json;
using HomeBlaze.Virtual.Http;
using HomeBlaze.Virtual.Json;
using HomeBlaze.Virtual.Model;
using HomeBlaze.Virtual.Tests.Testing;
using Microsoft.Extensions.Time.Testing;

namespace HomeBlaze.Virtual.Tests.Http;

public class HttpSourcePreviewTests
{
    private const string Url = "http://meter.local/status?token=secret";
    private const int ShownCharacters = 102_400;

    private readonly TestHttpHandler _handler = new();

    private Task<HttpSourceAnswer> FetchAsync(HttpSource source, CancellationToken cancellationToken = default) =>
        HttpSourcePreview.FetchAsync(new HttpSourceReader(new HttpClient(_handler) { Timeout = Timeout.InfiniteTimeSpan }, new FakeTimeProvider()), source, cancellationToken);

    [Fact]
    public async Task WhenTheSourceAnswersJson_ThenTheAnswerShowsItIndented()
    {
        // Arrange
        _handler.Answer(Url, """{"power":57,"phases":[{"volts":230.5},{}],"empty":[],"note":"a, b: <c> \"d\""}""");

        // Act
        var answer = await FetchAsync(new HttpSource { Url = Url });

        // Assert
        Assert.Null(answer.Error);
        Assert.Equal(
            """
            {
              "power": 57,
              "phases": [
                {
                  "volts": 230.5
                },
                {}
              ],
              "empty": [],
              "note": "a, b: <c> \"d\""
            }
            """.ReplaceLineEndings("\n"),
            answer.DisplayText);
        Assert.Equal("57", Evaluate(answer, "$.power", VirtualDataType.Number));
    }

    [Fact]
    public async Task WhenTheSourceFails_ThenTheAnswerHasTheErrorWithoutTheUrl()
    {
        // Arrange
        _handler.Answer(Url, "{}", HttpStatusCode.InternalServerError);

        // Act
        var answer = await FetchAsync(new HttpSource { Url = Url });

        // Assert
        Assert.Equal("The server answered 500.", answer.Error);
        Assert.Null(answer.DisplayText);
        Assert.Equal("The server answered 500.", Evaluate(answer, "$.power", VirtualDataType.Number));
    }

    [Theory]
    [InlineData("ftp://meter.local/status", "The URL must be an absolute http or https URL.")]
    [InlineData("http://user:secret@meter.local/status", "The URL must not contain credentials.")]
    public async Task WhenTheSourceIsInvalid_ThenTheAnswerHasTheIssueAndNothingIsRequested(string url, string expected)
    {
        // Act
        var answer = await FetchAsync(new HttpSource { Url = url });

        // Assert
        Assert.Equal(expected, answer.Error);
        Assert.Equal(0, _handler.GetRequestCount(url));
    }

    [Fact]
    public async Task WhenTheFetchIsCanceled_ThenItThrowsOperationCanceledException()
    {
        // Arrange
        _handler.Hold(Url);
        using var cancellation = new CancellationTokenSource();
        var fetch = FetchAsync(new HttpSource { Url = Url }, cancellation.Token);

        // Act
        await cancellation.CancelAsync();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fetch);
    }

    [Fact]
    public async Task WhenTheAnswerIsLargerThanTheShownPart_ThenTheTextIsCutWithANoteAndTheWholeAnswerIsEvaluated()
    {
        // Arrange
        var filler = new string('x', 200_000);
        _handler.Answer(Url, $$"""{"filler":"{{filler}}","last":1}""");

        // Act
        var answer = await FetchAsync(new HttpSource { Url = Url });

        // Assert
        Assert.EndsWith("\n(Only the first 100 KB of the answer are shown.)", answer.DisplayText);
        Assert.Equal(ShownCharacters + "\n(Only the first 100 KB of the answer are shown.)".Length, answer.DisplayText!.Length);
        Assert.Equal("1", Evaluate(answer, "$.last", VirtualDataType.Number));
    }

    [Fact]
    public void WhenTheCutFallsBetweenASurrogatePair_ThenThePairIsLeftOut()
    {
        // Arrange: the opening quote and the letters fill all but the last shown character, where the pair begins.
        var json = "\"" + new string('a', ShownCharacters - 2) + "\U0001F600 and more\"";

        // Act
        var answer = CreateAnswer(json);

        // Assert
        var displayText = answer.DisplayText!;
        var shown = displayText[..displayText.IndexOf('\n')];
        Assert.Equal(ShownCharacters - 1, shown.Length);
        Assert.False(char.IsSurrogate(shown[^1]));
    }

    [Theory]
    [InlineData("$.power", null, VirtualDataType.Number, true, "57")]
    [InlineData("$.missing", null, VirtualDataType.Number, true, "No value")]
    [InlineData("$.power", null, VirtualDataType.Duration, true, "00:00:57")]
    [InlineData("$.on", null, VirtualDataType.Boolean, true, "True")]
    [InlineData("$.name", null, VirtualDataType.Text, true, "Meter <1>")]
    [InlineData("$.phases", null, VirtualDataType.Number, false, "The result is an array, not a number. Add an index such as [0] to the query to take the first item.")]
    [InlineData("$.phases[*]", null, VirtualDataType.Number, false, "The query finds 2 values; set aggregate to combine them.")]
    [InlineData("$.phases[*]", VirtualAggregate.Count, VirtualDataType.Number, true, "2")]
    [InlineData("$.phases[*]", VirtualAggregate.Maximum, VirtualDataType.Number, true, "7")]
    [InlineData("$.missing[*]", VirtualAggregate.Count, VirtualDataType.Number, true, "No value")]
    [InlineData("$.power", VirtualAggregate.Maximum, VirtualDataType.Number, false, "The aggregate needs a query that selects several values, such as $.channels[*].power.")]
    [InlineData("$.power", null, (VirtualDataType)99, false, "The data type is not known.")]
    public void WhenAQueryIsEvaluated_ThenTheValueIsShownAsTheSubjectConvertsIt(
        string query, VirtualAggregate? aggregate, VirtualDataType dataType, bool expectedIsValue, string expected)
    {
        // Arrange
        var answer = CreateAnswer("""{"power":57,"on":1,"name":"Meter <1>","phases":[1,7]}""");

        // Act
        var isValue = HttpSourcePreview.TryEvaluate(answer, query, aggregate, dataType, out var text);

        // Assert
        Assert.Equal(expectedIsValue, isValue);
        Assert.Equal(expected, text);
    }

    [Fact]
    public void WhenTheQueryIsNotValid_ThenItsErrorIsShown()
    {
        // Arrange
        var answer = CreateAnswer("""{"power":57}""");
        Assert.False(JsonQuery.TryParse("$.power[", null, out _, out var expected));

        // Act
        var isValue = HttpSourcePreview.TryEvaluate(answer, "$.power[", null, VirtualDataType.Number, out var text);

        // Assert
        Assert.False(isValue);
        Assert.Equal(expected, text);
    }

    [Theory]
    [InlineData("""{"t":"\ud800"}""")]
    [InlineData("{\"t\":\"\uD800\"}")]
    public void WhenATextHasAnUnpairedSurrogate_ThenEvaluateGivesWhatTheSubjectGivesAndDoesNotThrow(string json)
    {
        // Arrange
        var answer = CreateAnswer(json);

        // Act
        var text = Evaluate(answer, "$.t", VirtualDataType.Text);

        // Assert
        Assert.Equal(EvaluateAsTheSubject(Encoding.UTF8.GetBytes(json), "$.t", VirtualDataType.Text), text);
        Assert.NotNull(answer.DisplayText);
    }

    [Fact]
    public async Task WhenATextHasInvalidUtf8_ThenTheAnswerIsShownAndEvaluateGivesTheErrorOfTheSubject()
    {
        // Arrange
        byte[] body = [.. "{\"t\":\"a"u8, 0xFF, .. "\",\"n\":2}"u8];
        _handler.Answer(Url, () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) });

        // Act
        var answer = await FetchAsync(new HttpSource { Url = Url });

        // Assert
        Assert.Null(answer.Error);
        Assert.Contains("\"a\uFFFD\"", answer.DisplayText);
        Assert.Equal(EvaluateAsTheSubject(body, "$.t", VirtualDataType.Text), Evaluate(answer, "$.t", VirtualDataType.Text));
        Assert.Equal("2", Evaluate(answer, "$.n", VirtualDataType.Number));
    }

    [Theory]
    [InlineData("""{"channels":[{"id":15},{"id":1},{"id":"a/b"},{"id":1},{}]}""", "2 items: 15, 1; skipped 2 items without a usable key, 1 item with a key used before")]
    [InlineData("""{"channels":[{"id":1}]}""", "1 item: 1")]
    [InlineData("""{"channels":[]}""", "0 items")]
    public void WhenADictionaryIsEvaluated_ThenTheCountTheKeysInAnswerOrderAndTheSkippedItemsAreShown(string json, string expected)
    {
        // Arrange
        var answer = CreateAnswer(json);

        // Act
        var isValue = HttpSourcePreview.TryEvaluateDictionary(answer, "$.channels[*]", "$.id", out var text);

        // Assert
        Assert.True(isValue);
        Assert.Equal(expected, text);
    }

    [Fact]
    public void WhenADictionaryHasMoreThanTenItems_ThenTheFirstTenKeysAreShown()
    {
        // Arrange
        var answer = CreateAnswer($$"""{"channels":[{{string.Join(",", Enumerable.Range(1, 12).Select(id => $$"""{"id":{{id}}}"""))}}]}""");

        // Act
        HttpSourcePreview.TryEvaluateDictionary(answer, "$.channels[*]", "$.id", out var text);

        // Assert
        Assert.Equal("12 items: 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, ...", text);
    }

    [Theory]
    [InlineData("$.channels[*]", "$.id[", "Key: ")]
    [InlineData("$.channels[*]", "$.ids[*]", "The key needs a query that selects one value, such as $.channelId.")]
    [InlineData("$.channels", "$.id", "A dictionary needs a query that selects its items, such as $.channels[*].")]
    [InlineData("$.missing[*]", "$.id", "The query finds no array.")]
    public void WhenADictionaryCannotBeRead_ThenTheErrorIsShown(string query, string key, string expected)
    {
        // Arrange
        var answer = CreateAnswer("""{"channels":[{"id":1}]}""");

        // Act
        var isValue = HttpSourcePreview.TryEvaluateDictionary(answer, query, key, out var text);

        // Assert
        Assert.False(isValue);
        Assert.StartsWith(expected, text);
    }

    [Theory]
    [InlineData("$.snr", null, "40")]
    [InlineData("$.levels[*]", VirtualAggregate.Maximum, "7")]
    [InlineData("$.missing", null, "No value")]
    public void WhenAnItemEntryIsEvaluated_ThenItHasTheValueOfTheFirstItemWithAUsableKey(string itemQuery, VirtualAggregate? aggregate, string expected)
    {
        // Arrange
        var answer = CreateAnswer("""{"channels":[{"snr":1},{"id":15,"snr":40,"levels":[3,7]},{"id":1,"snr":38}]}""");

        // Act
        var isValue = HttpSourcePreview.TryEvaluateItem(answer, "$.channels[*]", "$.id", itemQuery, aggregate, VirtualDataType.Number, out var text);

        // Assert
        Assert.True(isValue);
        Assert.Equal(expected, text);
    }

    [Theory]
    [InlineData("""{"channels":[{"snr":1}]}""", "$.snr", "The dictionary has no usable item.")]
    [InlineData("""{"channels":[{"id":1,"levels":[3,7]}]}""", "$.levels[*]", "The query finds 2 values; set aggregate to combine them.")]
    [InlineData("""{"other":1}""", "$.snr", "The query finds no array.")]
    public void WhenAnItemEntryCannotBeEvaluated_ThenTheErrorIsShown(string json, string itemQuery, string expected)
    {
        // Arrange
        var answer = CreateAnswer(json);

        // Act
        var isValue = HttpSourcePreview.TryEvaluateItem(answer, "$.channels[*]", "$.id", itemQuery, null, VirtualDataType.Number, out var text);

        // Assert
        Assert.False(isValue);
        Assert.Equal(expected, text);
    }

    [Fact]
    public void WhenADictionaryKeyHasAnUnpairedSurrogate_ThenTheItemIsSkippedAndNothingThrows()
    {
        // Arrange
        var answer = CreateAnswer("""{"channels":[{"id":"\ud800","snr":1},{"id":1,"snr":40}]}""");

        // Act
        var isDictionary = HttpSourcePreview.TryEvaluateDictionary(answer, "$.channels[*]", "$.id", out var dictionaryText);
        var isItem = HttpSourcePreview.TryEvaluateItem(answer, "$.channels[*]", "$.id", "$.snr", null, VirtualDataType.Number, out var itemText);

        // Assert
        Assert.True(isDictionary);
        Assert.True(isItem);
        Assert.Equal("1 item: 1; skipped 1 item without a usable key", dictionaryText);
        Assert.Equal("40", itemText);
    }

    [Fact]
    public void WhenAFailedReadHasNoError_ThenTheAnswerCannotBeCreated()
    {
        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => new HttpSourceAnswer((string)null!));
    }

    [Fact]
    public void WhenTheReadFailed_ThenTheDictionaryAndItsItemEntriesShowItsError()
    {
        // Arrange
        var answer = new HttpSourceAnswer("The server answered 500.");

        // Act
        var isDictionary = HttpSourcePreview.TryEvaluateDictionary(answer, "$.channels[*]", "$.id", out var dictionaryText);
        var isItem = HttpSourcePreview.TryEvaluateItem(answer, "$.channels[*]", "$.id", "$.snr", null, VirtualDataType.Number, out var itemText);

        // Assert
        Assert.False(isDictionary);
        Assert.False(isItem);
        Assert.Equal("The server answered 500.", dictionaryText);
        Assert.Equal("The server answered 500.", itemText);
    }

    // An element of its own document, which needs no disposing.
    private static HttpSourceAnswer CreateAnswer(string json) => new(JsonElement.Parse(json));

    private static string Evaluate(HttpSourceAnswer answer, string query, VirtualDataType dataType)
    {
        HttpSourcePreview.TryEvaluate(answer, query, aggregate: null, dataType, out var text);
        return text;
    }

    // As HttpPolling evaluates the bytes it reads.
    private static string EvaluateAsTheSubject(byte[] body, string query, VirtualDataType dataType)
    {
        using var document = JsonDocument.Parse(body);
        Assert.True(JsonQuery.TryParse(query, null, out var parsed, out _));
        var result = parsed.Evaluate(document.RootElement, dataType);
        return result.Error ?? (string)result.Value!;
    }
}
