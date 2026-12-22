using System.Text.Json;
using HomeBlaze.Virtual.Dictionaries;

namespace HomeBlaze.Virtual.Tests.Dictionaries;

public class JsonDictionaryReadTests
{
    [Fact]
    public void WhenTheItemsHaveKeys_ThenTheyAreReadInOrder()
    {
        // Act
        var read = Read("""{"channels":[{"id":3},{"id":1}]}""", "$.channels[*]", "$.id");

        // Assert
        Assert.Null(read.Error);
        Assert.Equal(["3", "1"], read.Items!.Keys);
        Assert.Null(read.Skipped);
    }

    [Theory]
    [InlineData("1.0", "1")]
    [InlineData("1", "1")]
    [InlineData("1e2", "100")]
    [InlineData("1.5", "1.5")]
    [InlineData("1.50", "1.5")]
    [InlineData("0.10", "0.1")]
    [InlineData("1E-3", "0.001")]
    [InlineData("9007199254740993", "9007199254740993")]
    [InlineData("\"a-b.c:d_e\"", "a-b.c:d_e")]
    public void WhenAKeyIsANumberOrText_ThenItIsItsInvariantText(string json, string expected)
    {
        // Act
        var read = Read($$"""{"c":[{"id":{{json}}}]}""", "$.c[*]", "$.id");

        // Assert
        Assert.Null(read.Error);
        Assert.Equal(expected, Assert.Single(read.Items!).Key);
    }

    [Fact]
    public void WhenTheKeyIsNested_ThenItIsReadFromItsPath()
    {
        // Act
        var read = Read("""{"c":[{"info":{"id":"a"}},{"info":{"id":"b"}}]}""", "$.c[*]", "$.info.id");

        // Assert
        Assert.Equal(["a", "b"], read.Items!.Keys);
    }

    [Fact]
    public void WhenTheQueryHasAFilter_ThenOnlyTheMatchingItemsAreRead()
    {
        // Act
        var read = Read(
            """{"c":[{"id":1,"type":"sc_qam"},{"id":2,"type":"ofdm"},{"id":3,"type":"sc_qam"}]}""", "$.c[?@.type == 'sc_qam']", "$.id");

        // Assert
        Assert.Equal(["1", "3"], read.Items!.Keys);
    }

    [Fact]
    public void WhenTheQuerySelectsTheValuesOfAnObject_ThenTheyAreTheItems()
    {
        // Act
        var read = Read("""{"c":{"x":{"id":1},"y":{"id":2}}}""", "$.c.*", "$.id");

        // Assert
        Assert.Equal(["1", "2"], read.Items!.Keys);
    }

    [Fact]
    public void WhenANumberKeyDoesNotFitADecimal_ThenTheItemIsSkipped()
    {
        // Act
        var read = Read("""{"c":[{"id":1e40}]}""", "$.c[*]", "$.id");

        // Assert
        Assert.Empty(read.Items!);
        Assert.Equal("1 item without a usable key", read.Skipped);
    }

    [Theory]
    [InlineData("\"1/2\"")]
    [InlineData("\"a[0]\"")]
    [InlineData("\"x@y\"")]
    [InlineData("\"%2F\"")]
    [InlineData("\".\"")]
    [InlineData("\"..\"")]
    [InlineData("\"\"")]
    [InlineData("\" \"")]
    [InlineData("null")]
    [InlineData("true")]
    [InlineData("{}")]
    [InlineData(null)]
    public void WhenAKeyIsNotUsableInAPath_ThenTheItemIsSkippedAndCounted(string? json)
    {
        // Arrange
        var item = json is null ? "{}" : $$"""{"id":{{json}}}""";

        // Act
        var read = Read($$"""{"c":[{{item}}]}""", "$.c[*]", "$.id");

        // Assert
        Assert.Null(read.Error);
        Assert.Empty(read.Items!);
        Assert.Equal("1 item without a usable key", read.Skipped);
    }

    [Fact]
    public void WhenAKeyHasAnUnpairedSurrogate_ThenTheItemIsSkippedAndTheOthersAreRead()
    {
        // Act
        var read = Read("""{"c":[{"id":"\ud800"},{"id":"a"}]}""", "$.c[*]", "$.id");

        // Assert
        Assert.Null(read.Error);
        Assert.Equal(["a"], read.Items!.Keys);
        Assert.Equal("1 item without a usable key", read.Skipped);
    }

    [Fact]
    public void WhenAKeyIsUsedTwice_ThenTheFirstItemWins()
    {
        // Act
        var read = Read("""{"c":[{"id":1,"v":"a"},{"id":1,"v":"b"}]}""", "$.c[*]", "$.id");

        // Assert
        var item = Assert.Single(read.Items!);
        Assert.Equal("a", item.Value.GetProperty("v").GetString());
        Assert.Equal("1 item with a key used before", read.Skipped);
    }

    [Fact]
    public void WhenThereAreMoreThan500Items_ThenTheRestIsCounted()
    {
        // Arrange
        var items = string.Join(",", Enumerable.Range(0, 502).Select(index => $$"""{"id":{{index}}}"""));

        // Act
        var read = Read($$"""{"c":[{{items}}]}""", "$.c[*]", "$.id");

        // Assert
        Assert.Equal(500, read.Items!.Count);
        Assert.Equal("2 items over the limit of 500", read.Skipped);
    }

    [Fact]
    public void WhenSeveralKindsAreSkipped_ThenTheDescriptionJoinsThem()
    {
        // Act
        var read = Read("""{"c":[{"id":1},{"id":1},{},{}]}""", "$.c[*]", "$.id");

        // Assert
        Assert.Equal("2 items without a usable key, 1 item with a key used before", read.Skipped);
    }

    [Theory]
    [InlineData("$.missing[*]")]
    [InlineData("$.n[*]")]
    [InlineData("$.num[*]")]
    [InlineData("$.text[*]")]
    [InlineData("$.missing[?@.id == 1]")]
    [InlineData("$.missing.deeper[*]")]
    public void WhenTheArrayIsMissing_ThenTheErrorSaysSoAndThereAreNoItems(string query)
    {
        // Act
        var read = Read("""{"c":[{"id":1}],"n":null,"num":5,"text":"a"}""", query, "$.id");

        // Assert
        Assert.Equal("The query finds no array.", read.Error);
        Assert.Null(read.Items);
    }

    [Theory]
    [InlineData("""{"c":[]}""", "$.c[*]")]
    [InlineData("""{"c":{}}""", "$.c.*")]
    [InlineData("""{"c":[{"id":1,"type":"a"}]}""", "$.c[?@.type == 'b']")]
    public void WhenTheArrayIsEmptyOrNothingMatches_ThenThereAreNoItemsAndNoError(string document, string query)
    {
        // Act
        var read = Read(document, query, "$.id");

        // Assert
        Assert.Null(read.Error);
        Assert.NotNull(read.Items);
        Assert.Empty(read.Items);
    }

    // A self-contained copy of the document, as the items are only valid as long as the document they were read from.
    private static JsonDictionaryRead Read(string document, string query, string key)
    {
        Assert.True(JsonDictionaryRead.TryParseQueries(query, key, out var parsedQuery, out var parsedKey, out var error), error);
        using var json = JsonDocument.Parse(document);
        return JsonDictionaryRead.Read(json.RootElement.Clone(), parsedQuery, parsedKey);
    }
}
