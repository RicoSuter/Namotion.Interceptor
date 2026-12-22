using System.Globalization;
using System.Text.Json;
using HomeBlaze.Virtual.Json;
using HomeBlaze.Virtual.Model;

namespace HomeBlaze.Virtual.Tests.Json;

public class JsonQueryTests
{
    private const string Answer =
        """
        {"channels":[{"id":3,"type":"sc_qam","snr":40.5,"lock":true},{"id":1,"type":"ofdm","snr":null,"lock":false},{"id":7,"type":"sc_qam","m":"T3 time-out x"}],"empty":[],"nothing":null}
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
    [InlineData("$.channels[*].id", VirtualAggregate.Min, "1")]
    [InlineData("$.channels[*].id", VirtualAggregate.Max, "7")]
    [InlineData("$.channels[*].snr", VirtualAggregate.Max, "40.5")]
    [InlineData("$.empty[*]", VirtualAggregate.Min, null)]
    [InlineData("$.empty[*]", VirtualAggregate.Max, null)]
    [InlineData("$.missing[*]", VirtualAggregate.Min, null)]
    [InlineData("$.missing[*]", VirtualAggregate.Max, null)]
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
    [InlineData("$.channels[*].type", VirtualAggregate.Min, VirtualDataType.Number, "text")]
    [InlineData("$.channels[*].lock", VirtualAggregate.Max, VirtualDataType.Number, "true or false")]
    [InlineData("$.channels[*]", VirtualAggregate.Sum, VirtualDataType.Number, "an object")]
    [InlineData("$.*", VirtualAggregate.Max, VirtualDataType.Number, "an array")]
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
    [InlineData("""{"a":[1,1e400]}""", VirtualAggregate.Max)]
    [InlineData("""{"a":[1e400,1]}""", VirtualAggregate.Min)]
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

    [Theory]
    [InlineData("""{"a":[null,5]}""", VirtualAggregate.First, "5")]
    public void WhenAValueIsNull_ThenTheAggregateSkipsIt(string json, VirtualAggregate aggregate, string expected)
    {
        // Act
        var (success, value, error) = Evaluate(json, "$.a[*]", aggregate, VirtualDataType.Number);

        // Assert
        Assert.True(success);
        Assert.Null(error);
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), value);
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
    [InlineData("$.channels[*].id", VirtualAggregate.Sum, VirtualDataType.Text, "11")]
    [InlineData("$.channels[*].snr", VirtualAggregate.Max, VirtualDataType.Text, "40.5")]
    [InlineData("$.channels[*].type", VirtualAggregate.First, VirtualDataType.Text, "sc_qam")]
    public void WhenATextIsRead_ThenTheAggregateIsConverted(
        string query, VirtualAggregate aggregate, VirtualDataType dataType, string expected)
    {
        // Act
        var (success, value, _) = Evaluate(Answer, query, aggregate, dataType);

        // Assert
        Assert.True(success);
        Assert.Equal(expected, value);
    }

    [Fact]
    public void WhenADurationIsSummed_ThenItIsInSeconds()
    {
        // Act
        var (success, value, _) = Evaluate(Answer, "$.channels[*].id", VirtualAggregate.Sum, VirtualDataType.Duration);

        // Assert
        Assert.True(success);
        Assert.Equal(TimeSpan.FromSeconds(11), value);
    }

    [Fact]
    public void WhenValuesAreCountedAsBoolean_ThenZeroIsFalse()
    {
        // Act
        var (success, value, _) = Evaluate(Answer, "$.empty[*]", VirtualAggregate.Count, VirtualDataType.Boolean);

        // Assert
        Assert.True(success);
        Assert.False(Assert.IsType<bool>(value));
    }

    [Theory]
    [InlineData("$.channels[0].snr")]
    [InlineData("$")]
    public void WhenAnAggregateHasASingularQuery_ThenParsingFails(string text)
    {
        // Act
        var success = JsonQuery.TryParse(text, VirtualAggregate.Max, out var query, out var error);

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

    [Fact]
    public void WhenAQueryParses_ThenItHasThePath()
    {
        // Act
        var success = JsonQuery.TryParse("$.channels[*].id", VirtualAggregate.Sum, out var query, out _);

        // Assert
        Assert.True(success);
        Assert.Equal("$.channels[*].id", query!.Path.Text);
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
