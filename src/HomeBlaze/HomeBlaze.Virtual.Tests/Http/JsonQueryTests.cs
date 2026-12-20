using System.Text.Json;
using HomeBlaze.Virtual.Http;
using HomeBlaze.Virtual.Model;

namespace HomeBlaze.Virtual.Tests.Http;

public class JsonQueryTests
{
    private const string Document = """{"c":[{"id":3,"on":true,"p":52.5},{"id":4,"on":false,"p":57}]}""";

    [Theory]
    [InlineData("length(c)", VirtualDataType.Number, 2)]
    [InlineData("length(c[?on])", VirtualDataType.Number, 1)]
    [InlineData("max(c[].p)", VirtualDataType.Number, 57)]
    [InlineData("c[?id==`4`] | [0].p", VirtualDataType.Number, 57)]
    public void WhenQueryMatches_ThenItIsTheTypedValue(string text, VirtualDataType dataType, int expected)
    {
        // Act
        var success = Evaluate(text, dataType, out var value, out var error);

        // Assert
        Assert.True(success);
        Assert.Null(error);
        Assert.Equal((decimal)expected, value);
    }

    [Theory]
    [InlineData("c[?id==`9`] | [0].p")]
    [InlineData("missing")]
    [InlineData("max(missing)")]
    public void WhenNothingIsFound_ThenThereIsNoValueAndNoError(string text)
    {
        // Act
        var success = Evaluate(text, VirtualDataType.Number, out var value, out var error);

        // Assert
        Assert.True(success);
        Assert.Null(value);
        Assert.Null(error);
    }

    [Fact]
    public void WhenAComparisonHasAMissingField_ThenItIsFalseAndNotNoValue()
    {
        // Act
        var success = Evaluate("missing == `1`", VirtualDataType.Boolean, out var value, out _);

        // Assert
        Assert.True(success);
        Assert.False(Assert.IsType<bool>(value));
    }

    [Fact]
    public void WhenFilterIsNotIndexed_ThenTheErrorSuggestsTheFirstItem()
    {
        // Act
        var success = Evaluate("c[?id==`4`].p", VirtualDataType.Number, out _, out var error);

        // Assert
        Assert.False(success);
        Assert.Contains("| [0]", error);
    }

    [Theory]
    [InlineData("c..p")]
    [InlineData("length(c")]
    [InlineData("nofunc(c)")]
    [InlineData("")]
    [InlineData("   ")]
    public void WhenQueryIsInvalid_ThenParseFailsWithAnError(string text)
    {
        // Act
        var success = JsonQuery.TryParse(text, out var query, out var error);

        // Assert
        Assert.False(success);
        Assert.Null(query);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Theory]
    [InlineData(VirtualDataType.Number)]
    [InlineData(VirtualDataType.Text)]
    [InlineData(VirtualDataType.DateTime)]
    public void WhenResultIsNotValidUtf16_ThenEvaluateGivesAnErrorAndDoesNotThrow(VirtualDataType dataType)
    {
        // Arrange
        Assert.True(JsonQuery.TryParse("t", out var query, out _));
        using var document = JsonDocument.Parse("{\"t\":\"\\ud800\"}");

        // Act
        var success = query.TryEvaluate(document.RootElement, dataType, out var value, out var error);

        // Assert
        Assert.False(success);
        Assert.Null(value);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void WhenQueryIsEvaluatedManyTimes_ThenValuesDoNotDependOnDisposedResults()
    {
        // Arrange
        JsonQuery.TryParse("c[0].id", out var query, out _);
        using var document = JsonDocument.Parse(Document);

        // Act
        var first = query!.TryEvaluate(document.RootElement, VirtualDataType.Text, out var firstValue, out _);
        var second = query.TryEvaluate(document.RootElement, VirtualDataType.Text, out var secondValue, out _);

        // Assert
        Assert.True(first);
        Assert.True(second);
        Assert.Equal("3", firstValue);
        Assert.Equal("3", secondValue);
    }

    private static bool Evaluate(string text, VirtualDataType dataType, out object? value, out string? error)
    {
        Assert.True(JsonQuery.TryParse(text, out var query, out var parseError), parseError);
        using var document = JsonDocument.Parse(Document);
        return query.TryEvaluate(document.RootElement, dataType, out value, out error);
    }
}
