using System.Text.Json;
using HomeBlaze.Virtual.Json;
using HomeBlaze.Virtual.Lists;

namespace HomeBlaze.Virtual.Tests.Lists;

public class JsonListReadTests
{
    [Fact]
    public void WhenTheItemsHaveKeys_ThenTheyAreReadInOrder()
    {
        // Act
        using var read = Read("""{"channels":[{"id":3},{"id":1}]}""", "channels", "id");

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
        using var read = Read($$"""{"c":[{"id":{{json}}}]}""", "c", "id");

        // Assert
        Assert.Null(read.Error);
        Assert.Equal(expected, Assert.Single(read.Items!).Key);
    }

    [Fact]
    public void WhenTheSourceIsDisposed_ThenTheItemsStayValid()
    {
        // Arrange
        var json = JsonDocument.Parse("""{"c":[{"id":3,"v":"a"},{"id":1,"v":"b"}]}""");
        Assert.True(JsonQuery.TryParse("c", out var query, out _));
        Assert.True(JsonQuery.TryParse("id", out var key, out _));
        using var read = JsonListRead.Read(json.RootElement, query, key);

        // Act
        json.Dispose();

        // Assert
        Assert.Equal(["3", "1"], read.Items!.Keys);
        Assert.Equal("b", read.Items["1"].GetProperty("v").GetString());
    }

    [Fact]
    public void WhenANumberKeyDoesNotFitADecimal_ThenTheItemIsSkipped()
    {
        // Act
        using var read = Read("""{"c":[{"id":1e40}]}""", "c", "id");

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
        using var read = Read($$"""{"c":[{{item}}]}""", "c", "id");

        // Assert
        Assert.Null(read.Error);
        Assert.Empty(read.Items!);
        Assert.Equal("1 item without a usable key", read.Skipped);
    }

    [Fact]
    public void WhenAKeyIsUsedTwice_ThenTheFirstItemWins()
    {
        // Act
        using var read = Read("""{"c":[{"id":1,"v":"a"},{"id":1,"v":"b"}]}""", "c", "id");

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
        using var read = Read($$"""{"c":[{{items}}]}""", "c", "id");

        // Assert
        Assert.Equal(500, read.Items!.Count);
        Assert.Equal("2 items over the limit of 500", read.Skipped);
    }

    [Fact]
    public void WhenSeveralKindsAreSkipped_ThenTheDescriptionJoinsThem()
    {
        // Act
        using var read = Read("""{"c":[{"id":1},{"id":1},{},{}]}""", "c", "id");

        // Assert
        Assert.Equal("2 items without a usable key, 1 item with a key used before", read.Skipped);
    }

    [Theory]
    [InlineData("missing", "The query finds no list.")]
    [InlineData("n", "The query finds no list.")]
    [InlineData("o", "The result is an object, not a list. Append \".*\" to the query to take its values.")]
    [InlineData("num", "The result is not a list.")]
    [InlineData("abs(c)", "The query could not be applied to the answer.")]
    public void WhenTheResultIsNoList_ThenTheErrorSaysWhy(string query, string expected)
    {
        // Act
        using var read = Read("""{"c":[1],"n":null,"o":{"a":1},"num":5}""", query, "id");

        // Assert
        Assert.Equal(expected, read.Error);
        Assert.Null(read.Items);
    }

    [Fact]
    public void WhenTheListIsEmpty_ThenThereAreNoItemsAndNoError()
    {
        // Act
        using var read = Read("""{"c":[]}""", "c", "id");

        // Assert
        Assert.Null(read.Error);
        Assert.NotNull(read.Items);
        Assert.Empty(read.Items);
    }

    private static JsonListRead Read(string document, string query, string key)
    {
        Assert.True(JsonQuery.TryParse(query, out var parsedQuery, out _));
        Assert.True(JsonQuery.TryParse(key, out var parsedKey, out _));
        using var json = JsonDocument.Parse(document);
        return JsonListRead.Read(json.RootElement, parsedQuery, parsedKey);
    }
}
