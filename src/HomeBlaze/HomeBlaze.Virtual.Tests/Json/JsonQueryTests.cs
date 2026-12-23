using System.Globalization;
using System.Text.Json;
using HomeBlaze.Virtual.Json;
using HomeBlaze.Virtual.Model;

namespace HomeBlaze.Virtual.Tests.Json;

public class JsonQueryTests
{
    private const string Answer =
        """
        {"channels":[{"id":3,"type":"sc_qam","snr":40.5,"lock":true},{"id":1,"type":"ofdm","snr":null,"lock":false},{"id":7,"type":"sc_qam","m":"T3 time-out x","time":"2026-12-20T14:00:00Z"}],"empty":[],"nothing":null}
        """;

    [Theory]
    [InlineData("$.channels[0].snr", null, "40.5")]
    [InlineData("$.channels[?@.id == 7].id", null, "7")]
    [InlineData("$.missing", null, null)]
    [InlineData("$.nothing", null, null)]
    [InlineData("$.empty[*]", null, null)]
    [InlineData("$.missing[*]", null, null)]
    [InlineData("$.channels[*].snr", VirtualAggregate.Count, "1")]
    [InlineData("$.channels[*].id", VirtualAggregate.Count, "3")]
    [InlineData("$.channels[*]", VirtualAggregate.Count, "3")]
    [InlineData("$.empty[*]", VirtualAggregate.Count, "0")]
    [InlineData("$.missing[*]", VirtualAggregate.Count, null)]
    [InlineData("$.nothing[*]", VirtualAggregate.Count, null)]
    [InlineData("$.channels[*].id", VirtualAggregate.Sum, "11")]
    [InlineData("$.channels[*].snr", VirtualAggregate.Sum, "40.5")]
    [InlineData("$.empty[*]", VirtualAggregate.Sum, "0")]
    [InlineData("$.missing[*]", VirtualAggregate.Sum, null)]
    [InlineData("$.channels[*].id", VirtualAggregate.Minimum, "1")]
    [InlineData("$.channels[*].id", VirtualAggregate.Maximum, "7")]
    [InlineData("$.channels[*].snr", VirtualAggregate.Maximum, "40.5")]
    [InlineData("$.empty[*]", VirtualAggregate.Minimum, null)]
    [InlineData("$.empty[*]", VirtualAggregate.Maximum, null)]
    [InlineData("$.missing[*]", VirtualAggregate.Minimum, null)]
    [InlineData("$.missing[*]", VirtualAggregate.Maximum, null)]
    [InlineData("$.channels[?@.type == 'sc_qam'].id", VirtualAggregate.First, "3")]
    [InlineData("$.channels[*].snr", VirtualAggregate.First, "40.5")]
    [InlineData("$.empty[*]", VirtualAggregate.First, null)]
    [InlineData("$.missing[*]", VirtualAggregate.First, null)]
    public void WhenANumberIsRead_ThenItIsTheValueOrNone(string query, VirtualAggregate? aggregate, string? expected)
    {
        // Act
        var (success, value, error) = Evaluate(Answer, query, aggregate, VirtualDataType.Number);

        // Assert
        Assert.True(success);
        Assert.Null(error);
        Assert.Equal(expected is null ? null : (object)decimal.Parse(expected, CultureInfo.InvariantCulture), value);
    }

    [Theory]
    [InlineData("$.channels[*].id", null, VirtualDataType.Number, "The query finds 3 values; set aggregate to combine them.")]
    [InlineData("$.channels[*].type", VirtualAggregate.Sum, VirtualDataType.Number, "text")]
    [InlineData("$.channels[*].type", VirtualAggregate.Minimum, VirtualDataType.Number, "text")]
    [InlineData("$.channels[*].lock", VirtualAggregate.Maximum, VirtualDataType.Number, "true or false")]
    [InlineData("$.channels[*]", VirtualAggregate.Sum, VirtualDataType.Number, "an object")]
    [InlineData("$.*", VirtualAggregate.Maximum, VirtualDataType.Number, "an array")]
    [InlineData("$.channels[*]", VirtualAggregate.First, VirtualDataType.Number, "an object")]
    [InlineData("$.channels[*].type", VirtualAggregate.First, VirtualDataType.Number, "not a number")]
    [InlineData("$.channels[*].id", VirtualAggregate.Sum, VirtualDataType.DateTime, "not a date and time")]
    [InlineData("$.channels[*].id", VirtualAggregate.Sum, VirtualDataType.Boolean, "not 0 or 1")]
    public void WhenTheValuesDoNotFit_ThenTheEntryHasAnError(
        string query, VirtualAggregate? aggregate, VirtualDataType dataType, string expected)
    {
        // Act
        var (success, value, error) = Evaluate(Answer, query, aggregate, dataType);

        // Assert
        Assert.False(success);
        Assert.Null(value);
        Assert.Contains(expected, error);
    }

    [Theory]
    [InlineData("""{"a":["1"]}""", VirtualAggregate.Sum)]
    [InlineData("""{"a":[1e400]}""", VirtualAggregate.Sum)]
    [InlineData("""{"a":[1,1e400]}""", VirtualAggregate.Maximum)]
    [InlineData("""{"a":[1e400,1]}""", VirtualAggregate.Minimum)]
    [InlineData("""{"a":[1e400]}""", VirtualAggregate.First)]
    public void WhenAnAggregatedValueIsNotAUsableNumber_ThenTheEntryHasAnError(string json, VirtualAggregate aggregate)
    {
        // Act
        var (success, value, error) = Evaluate(json, "$.a[*]", aggregate, VirtualDataType.Number);

        // Assert
        Assert.False(success);
        Assert.Null(value);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void WhenAValueIsNull_ThenTheAggregateSkipsIt()
    {
        // Act
        var (success, value, error) = Evaluate("""{"a":[null,5]}""", "$.a[*]", VirtualAggregate.First, VirtualDataType.Number);

        // Assert
        Assert.True(success);
        Assert.Null(error);
        Assert.Equal(5m, value);
    }

    [Fact]
    public void WhenASumOverflowsDecimal_ThenTheEntryHasAnError()
    {
        // Act
        var (success, value, error) = Evaluate("""{"a":[7.9e28,7.9e28]}""", "$.a[*]", VirtualAggregate.Sum, VirtualDataType.Number);

        // Assert
        Assert.False(success);
        Assert.Null(value);
        Assert.Equal("The sum is too large.", error);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(VirtualAggregate.Count)]
    [InlineData(VirtualAggregate.Sum)]
    [InlineData(VirtualAggregate.First)]
    public void WhenAQuerySelectsMoreValuesThanTheLimit_ThenTheEntryHasAnError(VirtualAggregate? aggregate)
    {
        // Arrange
        var json = $"{{\"a\":[{string.Join(",", Enumerable.Repeat(1, 10_001))}]}}";

        // Act
        var (success, value, error) = Evaluate(json, "$.a[*]", aggregate, VirtualDataType.Number);

        // Assert
        Assert.False(success);
        Assert.Null(value);
        Assert.Equal("The query selects more than 10000 values, the limit of a query.", error);
    }

    [Fact]
    public void WhenAnAggregateSelectsAsManyValuesAsTheLimit_ThenItCombinesAll()
    {
        // Arrange
        var json = $"{{\"a\":[{string.Join(",", Enumerable.Repeat(1, 10_000))}]}}";

        // Act
        var (success, value, error) = Evaluate(json, "$.a[*]", VirtualAggregate.Sum, VirtualDataType.Number);

        // Assert
        Assert.True(success, error);
        Assert.Equal(10_000m, value);
    }

    public static TheoryData<string, VirtualAggregate, VirtualDataType, object> ConvertedAggregates() => new()
    {
        { "$.channels[*].id", VirtualAggregate.Sum, VirtualDataType.Text, "11" },
        { "$.channels[*].snr", VirtualAggregate.Maximum, VirtualDataType.Text, "40.5" },
        { "$.channels[*].type", VirtualAggregate.First, VirtualDataType.Text, "sc_qam" },
        { "$.channels[*].id", VirtualAggregate.Sum, VirtualDataType.Duration, TimeSpan.FromSeconds(11) },
        { "$.empty[*]", VirtualAggregate.Sum, VirtualDataType.Boolean, false },
        { "$.channels[*].time", VirtualAggregate.First, VirtualDataType.DateTime, new DateTimeOffset(2026, 12, 20, 14, 0, 0, TimeSpan.Zero) }
    };

    [Theory]
    [MemberData(nameof(ConvertedAggregates))]
    public void WhenAnAggregateIsRead_ThenItIsConvertedToTheDataType(
        string query, VirtualAggregate aggregate, VirtualDataType dataType, object expected)
    {
        // Act
        var (success, value, error) = Evaluate(Answer, query, aggregate, dataType);

        // Assert
        Assert.True(success, error);
        Assert.Equal(expected, value);
    }

    [Theory]
    [InlineData("$.channels[0].snr")]
    [InlineData("$")]
    public void WhenAnAggregateHasASingularQuery_ThenParsingFails(string text)
    {
        // Act
        var success = JsonQuery.TryParse(text, VirtualAggregate.Maximum, out var query, out var error);

        // Assert
        Assert.False(success);
        Assert.Null(query);
        Assert.Equal("The aggregate needs a query that selects several values, such as $.channels[*].power.", error);
    }

    [Theory]
    [InlineData("$.channels[*].id")]
    [InlineData("$.channels[0].snr")]
    public void WhenTheAggregateIsNotKnown_ThenParsingFails(string text)
    {
        // Act
        var success = JsonQuery.TryParse(text, (VirtualAggregate)99, out var query, out var error);

        // Assert
        Assert.False(success);
        Assert.Null(query);
        Assert.Equal("The aggregate 99 is not known.", error);
    }

    [Theory]
    [InlineData("", "The query is empty.")]
    [InlineData("  ", "The query is empty.")]
    [InlineData("channels", "$")]
    public void WhenAQueryDoesNotParse_ThenParsingFails(string text, string expected)
    {
        // Act
        var success = JsonQuery.TryParse(text, null, out var query, out var error);

        // Assert
        Assert.False(success);
        Assert.Null(query);
        Assert.Contains(expected, error);
    }

    private static (bool Success, object? Value, string? Error) Evaluate(
        string json, string text, VirtualAggregate? aggregate, VirtualDataType dataType)
    {
        Assert.True(JsonQuery.TryParse(text, aggregate, out var query, out var parseError), parseError);

        using var document = JsonDocument.Parse(json);
        var success = query.TryEvaluate(document.RootElement, dataType, out var value, out var error);
        return (success, value, error);
    }
}
