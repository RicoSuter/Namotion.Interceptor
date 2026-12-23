using System.Text.Json;
using HomeBlaze.Virtual.Json.Path;

namespace HomeBlaze.Virtual.Tests.Json.Path;

public class JsonPathSelectTests
{
    private const string Answer =
        """
        {"channels":[{"id":3,"type":"sc_qam","snr":40.5,"lock":true},{"id":1,"type":"ofdm","snr":null,"lock":false},{"id":7,"type":"sc_qam","m":"T3 time-out x"}],"empty":[],"nothing":null,"dup":{"a":1,"a":2}}
        """;

    [Theory]
    [InlineData("$.channels[0].id", "3")]
    [InlineData("$['channels'][2]['id']", "7")]
    [InlineData("$.channels[5].id", "")]
    [InlineData("$.channels.id", "")]
    [InlineData("$.empty.a", "")]
    [InlineData("$.missing", "")]
    [InlineData("$.dup.a", "1")]
    public void WhenAPathIsSingular_ThenItSelectsOneValueOrNone(string query, string expected)
    {
        // Act
        var (values, isMissing) = Select(Answer, query);

        // Assert
        Assert.Equal(expected, values);
        Assert.False(isMissing);
        Assert.True(Parse(query).IsSingular);
    }

    [Theory]
    [InlineData("$.channels[*].id", "3,1,7")]
    [InlineData("$.channels[*].snr", "40.5,null")]
    [InlineData("$.dup.*", "1,2")]
    [InlineData("$.channels[0].*", "3,\"sc_qam\",40.5,true")]
    [InlineData("$.*[0].id", "3")]
    public void WhenAWildcardSelects_ThenValuesAreInDocumentOrder(string query, string expected)
    {
        // Act
        var selected = Select(Answer, query);

        // Assert
        Assert.Equal((expected, false), selected);
    }

    [Theory]
    [InlineData("$.channels[?@.type == 'sc_qam'].id", "3,7")]
    [InlineData("$.channels[?@.type != 'sc_qam'].id", "1")]
    [InlineData("$.channels[?@.snr != null].id", "3,7")]
    [InlineData("$.channels[?@.snr == null].id", "1")]
    [InlineData("$.channels[?@.snr > 40].id", "3")]
    [InlineData("$.channels[?40 < @.snr].id", "3")]
    [InlineData("$.channels[?@.snr <= 40.5].id", "3")]
    [InlineData("$.channels[?@.id >= 3].id", "3,7")]
    [InlineData("$.channels[?@.id < 3].id", "1")]
    [InlineData("$.channels[?@.id == '3'].id", "")]
    [InlineData("$.channels[?@.id != '3'].id", "3,1,7")]
    [InlineData("$.channels[?@.id == 3.0].id", "3")]
    [InlineData("$.channels[?@.lock == true].id", "3")]
    [InlineData("$.channels[?@.lock == false].id", "1")]
    [InlineData("$.channels[?@.lock != true].id", "1,7")]
    [InlineData("$.channels[?@.lock >= true].id", "3")]
    [InlineData("$.channels[?@.lock <= true].id", "3")]
    [InlineData("$.channels[?@.lock < true].id", "")]
    [InlineData("$.channels[?@.lock > false].id", "")]
    [InlineData("$.channels[?@.snr <= null].id", "1")]
    [InlineData("$.channels[?@.snr >= null].id", "1")]
    [InlineData("$.channels[?@.type < 'p'].id", "1")]
    [InlineData("$.channels[?@.type >= 'sc_qam'].id", "3,7")]
    [InlineData("$.channels[?@.type > 1].id", "")]
    [InlineData("$.channels[?@.type == 'sc_qam' && @.snr > 0].id", "3")]
    [InlineData("$.channels[?search(@.m, 'T3 time-out')].id", "7")]
    [InlineData("$.channels[?search(@.id, '3')].id", "")]
    [InlineData("$.channels[?search(@.m, 'T4')].id", "")]
    public void WhenAFilterSelects_ThenRfc9535SemanticsApply(string query, string expected)
    {
        // Act
        var (values, isMissing) = Select(Answer, query);

        // Assert
        Assert.Equal(expected, values);
        Assert.False(isMissing);
    }

    [Theory]
    [InlineData("""{"a":{"x":{"v":1},"y":{"v":2},"z":{"v":3}}}""", "$.a[?@.v > 1].v", "2,3")]
    [InlineData("""{"a":[1,2,3]}""", "$.a[?@ > 1]", "2,3")]
    [InlineData("""{"a":[{"b":[5]},{"b":[]},{"b":6}]}""", "$.a[?@.b[0] == 5].b[*]", "5")]
    [InlineData("""{"a":[{"b":[1,2]},{},{"b":[3]}]}""", "$.a[*].b[*]", "1,2,3")]
    public void WhenWildcardsAndFiltersNest_ThenTheyApplyToWhatExists(string json, string query, string expected)
    {
        // Act
        var (values, isMissing) = Select(json, query);

        // Assert
        Assert.Equal(expected, values);
        Assert.False(isMissing);
    }

    [Theory]
    [InlineData("$.missing[*]", true)]
    [InlineData("$.nothing[*]", true)]
    [InlineData("$.channels[0].id[*]", true)]
    [InlineData("$.nothing[?@.a == 1]", true)]
    [InlineData("$.missing.a[*].b", true)]
    [InlineData("$.empty[*]", false)]
    [InlineData("$.empty[?@.a == 1]", false)]
    [InlineData("$.channels[*].missing[*]", false)]
    public void WhenNothingIsSelected_ThenOnlyANonContainerForTheFirstWildcardIsMissing(string query, bool expected)
    {
        // Act
        var (values, isMissing) = Select(Answer, query);

        // Assert
        Assert.Equal(expected, isMissing);
        Assert.Equal("", values);
    }

    [Theory]
    [InlineData("$.a[?@.v == 0].v", "")]
    [InlineData("$.a[?@.v > 0].v", "")]
    [InlineData("$.a[?@.v < 0].v", "")]
    [InlineData("$.a[?@.v >= 0].v", "")]
    [InlineData("$.a[?@.v <= 0].v", "")]
    [InlineData("$.a[?@.v != 0].v", "1e400")]
    public void WhenANumberDoesNotFitDecimal_ThenItIsOnlyUnequal(string query, string expected)
    {
        // Act
        var (values, _) = Select("""{"a":[{"v":1e400}]}""", query);

        // Assert
        Assert.Equal(expected, values);
    }

    [Theory]
    [InlineData("$.a[?search(@.m, 'x')].id", "")]
    [InlineData("$.a[?@.m == 'x'].id", "")]
    [InlineData("$.a[?@.m < 'x'].id", "")]
    [InlineData("$.a[?@.m >= 'x'].id", "")]
    [InlineData("$.a[?@.m != 'x'].id", "1")]
    public void WhenATextHasAnUnpairedSurrogate_ThenItIsOnlyUnequal(string query, string expected)
    {
        // Act
        var (values, _) = Select("""{"a":[{"id":1,"m":"\ud800"}]}""", query);

        // Assert
        Assert.Equal(expected, values);
    }

    [Theory]
    [InlineData("$.a", "2")]
    [InlineData("$.missing", "")]
    public void WhenAMemberNameHasAnUnpairedSurrogate_ThenTheOtherMembersAreFound(string query, string expected)
    {
        // Act
        var (values, _) = Select("""{"\ud800":1,"a":2}""", query);

        // Assert
        Assert.Equal(expected, values);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void WhenTheIndexIsOutsideTheSelection_ThenItThrows(int index)
    {
        // Arrange
        using var document = JsonDocument.Parse(Answer);
        var selection = Parse("$.channels[0].id").Select(document.RootElement);

        // Act & Assert
        Assert.Throws<ArgumentOutOfRangeException>(() => selection[index]);
    }

    [Theory]
    [InlineData("$.a[*]")]
    [InlineData("$.a[?@ >= 0]")]
    [InlineData("$.*[*]")]
    public void WhenAQuerySelectsAsManyValuesAsTheLimit_ThenItSelectsAll(string query)
    {
        // Arrange
        using var document = JsonDocument.Parse(Numbers(JsonPath.MaximumSelectedValues));

        // Act
        var selection = Parse(query).Select(document.RootElement);

        // Assert
        Assert.Null(selection.Error);
        Assert.Equal(10_000, selection.Count);
    }

    [Theory]
    [InlineData("$.a[*]")]
    [InlineData("$.a[?@ >= 0]")]
    [InlineData("$.*[*]")]
    public void WhenAQuerySelectsMoreValuesThanTheLimit_ThenTheSelectionFails(string query)
    {
        // Arrange
        using var document = JsonDocument.Parse(Numbers(JsonPath.MaximumSelectedValues + 1));

        // Act
        var selection = Parse(query).Select(document.RootElement);

        // Assert
        Assert.Equal("The query selects more than 10000 values, the limit of a query.", selection.Error);
        Assert.False(selection.IsMissing);
        Assert.Equal(0, selection.Count);
    }

    [Fact]
    public void WhenASingularPathIsSelected_ThenNothingIsAllocated()
    {
        // Arrange
        using var document = JsonDocument.Parse(Answer);
        var path = Parse("$.channels[0].snr");
        var root = document.RootElement;
        var count = 0;
        for (var i = 0; i < 100; i++)
        {
            count += path.Select(root).Count;
        }

        // Act
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++)
        {
            count += path.Select(root).Count;
        }

        var after = GC.GetAllocatedBytesForCurrentThread();

        // Assert
        Assert.Equal(200, count);
        Assert.Equal(0, after - before);
    }

    private static JsonPath Parse(string query)
    {
        Assert.True(JsonPath.TryParse(query, out var path, out var error), error);
        return path;
    }

    private static (string Values, bool IsMissing) Select(string json, string query)
    {
        using var document = JsonDocument.Parse(json);
        var selection = Parse(query).Select(document.RootElement);

        var values = new string[selection.Count];
        for (var i = 0; i < values.Length; i++)
        {
            values[i] = selection[i].GetRawText();
        }

        return (string.Join(",", values), selection.IsMissing);
    }

    private static string Numbers(int count) =>
        $"{{\"a\":[{string.Join(",", Enumerable.Range(0, count))}]}}";
}
