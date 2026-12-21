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
        Assert.Equal("57", Evaluate(answer, "power", VirtualDataType.Number));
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
        Assert.Equal("The server answered 500.", Evaluate(answer, "power", VirtualDataType.Number));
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
        Assert.Equal("1", Evaluate(answer, "last", VirtualDataType.Number));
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
    [InlineData("power", VirtualDataType.Number, true, "57")]
    [InlineData("missing", VirtualDataType.Number, true, "No value")]
    [InlineData("power", VirtualDataType.Duration, true, "00:00:57")]
    [InlineData("on", VirtualDataType.Boolean, true, "True")]
    [InlineData("name", VirtualDataType.Text, true, "Meter <1>")]
    [InlineData("phases", VirtualDataType.Number, false, "The result is a list, not a number. Append \" | [0]\" to the query to take the first item.")]
    [InlineData("power", (VirtualDataType)99, false, "The data type is not known.")]
    public void WhenAQueryIsEvaluated_ThenTheValueIsShownAsTheSubjectConvertsIt(string query, VirtualDataType dataType, bool expectedIsValue, string expected)
    {
        // Arrange
        var answer = CreateAnswer("""{"power":57,"on":1,"name":"Meter <1>","phases":[1,2]}""");

        // Act
        var isValue = HttpSourcePreview.TryEvaluate(answer, query, dataType, out var text);

        // Assert
        Assert.Equal(expectedIsValue, isValue);
        Assert.Equal(expected, text);
    }

    [Fact]
    public void WhenTheQueryIsNotValid_ThenItsErrorIsShown()
    {
        // Arrange
        var answer = CreateAnswer("""{"power":57}""");

        // Act
        var isValue = HttpSourcePreview.TryEvaluate(answer, "power[", VirtualDataType.Number, out var text);

        // Assert
        Assert.False(isValue);
        Assert.StartsWith("The query is not valid:", text);
    }

    [Theory]
    [InlineData("""{"t":"\ud800"}""")]
    [InlineData("{\"t\":\"\uD800\"}")]
    public void WhenATextHasAnUnpairedSurrogate_ThenEvaluateGivesWhatTheSubjectGivesAndDoesNotThrow(string json)
    {
        // Arrange
        var answer = CreateAnswer(json);

        // Act
        var text = Evaluate(answer, "t", VirtualDataType.Text);

        // Assert
        Assert.Equal(EvaluateAsTheSubject(Encoding.UTF8.GetBytes(json), "t", VirtualDataType.Text), text);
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
        Assert.Equal(EvaluateAsTheSubject(body, "t", VirtualDataType.Text), Evaluate(answer, "t", VirtualDataType.Text));
        Assert.Equal("2", Evaluate(answer, "n", VirtualDataType.Number));
    }

    private const string ListAnswer = """{"items":[{"id":"a","v":1},{"id":"b","v":2},{"v":3},{"id":"a","v":4},{"id":"x/y","v":5}]}""";

    [Fact]
    public void WhenAListIsPreviewed_ThenItShowsTheKeysAndTheSkippedItems()
    {
        // Arrange
        var answer = CreateAnswer(ListAnswer);

        // Act
        var result = HttpSourcePreview.TryEvaluateList(answer, "items", "id", out var text);

        // Assert
        Assert.True(result);
        Assert.Equal("2 items: a, b; skipped 2 items without a usable key, 1 item with a key used before", text);
    }

    [Theory]
    [InlineData("""{"items":[{"id":1}]}""", "1 item: 1")]
    [InlineData("""{"items":[]}""", "0 items")]
    [InlineData("""{"items":[{"id":1},{"id":2},{"id":3},{"id":4},{"id":5},{"id":6},{"id":7},{"id":8},{"id":9},{"id":10}]}""", "10 items: 1, 2, 3, 4, 5, 6, 7, 8, 9, 10")]
    [InlineData("""{"items":[{"id":1},{"id":2},{"id":3},{"id":4},{"id":5},{"id":6},{"id":7},{"id":8},{"id":9},{"id":10},{"id":11}]}""", "11 items: 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, ...")]
    public void WhenAListHasNoSkippedItems_ThenTheTextShowsTheFirstTenKeys(string json, string expected)
    {
        // Act
        var result = HttpSourcePreview.TryEvaluateList(CreateAnswer(json), "items", "id", out var text);

        // Assert
        Assert.True(result);
        Assert.Equal(expected, text);
    }

    [Theory]
    [InlineData("missing", "id", "The query finds no list.")]
    [InlineData("items", "id[", "Key: The query is not valid: ")]
    public void WhenAListCannotBePreviewed_ThenTheErrorSaysWhy(string query, string key, string expected)
    {
        // Act
        var result = HttpSourcePreview.TryEvaluateList(CreateAnswer(ListAnswer), query, key, out var text);

        // Assert
        Assert.False(result);
        Assert.StartsWith(expected, text);
    }

    [Fact]
    public void WhenTheQueryOfAListIsNotValid_ThenTheErrorIsTheOneOfTheQuery()
    {
        // Arrange
        Assert.False(JsonQuery.TryParse("items[", out _, out var expected));

        // Act
        var result = HttpSourcePreview.TryEvaluateList(CreateAnswer(ListAnswer), "items[", "id", out var text);

        // Assert
        Assert.False(result);
        Assert.Equal(expected, text);
    }

    [Fact]
    public void WhenTheAnswerFailed_ThenTheListPreviewHasItsError()
    {
        // Act
        var result = HttpSourcePreview.TryEvaluateList(new HttpSourceAnswer("The source answered 500."), "items", "id", out var text);

        // Assert
        Assert.False(result);
        Assert.Equal("The source answered 500.", text);
    }

    [Fact]
    public void WhenAnItemQueryIsPreviewed_ThenItIsEvaluatedOnTheFirstUsableItem()
    {
        // Arrange
        var answer = CreateAnswer("""{"items":[{"v":1},{"id":"x/y","v":2},{"id":"b","v":3}]}""");

        // Act
        var result = HttpSourcePreview.TryEvaluateItem(answer, "items", "id", "v", VirtualDataType.Number, out var text);

        // Assert
        Assert.True(result);
        Assert.Equal("3", text);
    }

    [Fact]
    public void WhenAListHasNoUsableItem_ThenTheItemPreviewSaysSo()
    {
        // Act
        var result = HttpSourcePreview.TryEvaluateItem(CreateAnswer("""{"items":[{"v":1}]}"""), "items", "id", "v", VirtualDataType.Number, out var text);

        // Assert
        Assert.False(result);
        Assert.Equal("The list has no usable item.", text);
    }

    // An element of its own document, which needs no disposing.
    private static HttpSourceAnswer CreateAnswer(string json) => new(JsonElement.Parse(json));

    private static string Evaluate(HttpSourceAnswer answer, string query, VirtualDataType dataType)
    {
        HttpSourcePreview.TryEvaluate(answer, query, dataType, out var text);
        return text;
    }

    // As HttpPolling evaluates the bytes it reads.
    private static string EvaluateAsTheSubject(byte[] body, string query, VirtualDataType dataType)
    {
        using var document = JsonDocument.Parse(body);
        Assert.True(JsonQuery.TryParse(query, out var parsed, out _));
        return parsed.TryEvaluate(document.RootElement, dataType, out var value, out var error) ? (string)value! : error;
    }
}
