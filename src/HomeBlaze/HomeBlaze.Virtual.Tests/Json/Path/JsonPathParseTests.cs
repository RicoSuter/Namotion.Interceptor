using System.Text.Json;
using HomeBlaze.Virtual.Json.Path;
using HomeBlaze.Virtual.Json.Path.Filters;

namespace HomeBlaze.Virtual.Tests.Json.Path;

public class JsonPathParseTests
{
    [Theory]
    [InlineData("$")]
    [InlineData("$.a")]
    [InlineData("$.a.b_1")]
    [InlineData("$['switch:0']")]
    [InlineData("$[\"a b\"]")]
    [InlineData("$.a[0]")]
    [InlineData("$.a[*]")]
    [InlineData("$.a.*")]
    [InlineData("$.a[*].b")]
    [InlineData("$.a[?@.b == 'x']")]
    [InlineData("$.a[?@.b != null && @.c > 0]")]
    [InlineData("$.a[?@.b.c[0] >= -1.5e2]")]
    [InlineData("$.a[?'x' == @.b]")]
    [InlineData("$.a[?search(@.m, 'T3 time-out')]")]
    [InlineData("$.a[?search(@.m, \"T3\") && @.p == 'critical']")]
    [InlineData("$.a[ ?@.b == 1 ]")]
    [InlineData("$.a[ 0 ]")]
    [InlineData("$['a\\'b']")]
    [InlineData("$[\"\\u00e9\"]")]
    [InlineData("$ .a [0]")]
    [InlineData("$[ ? @ ['b'] <= true&&search( @ , 'x' ) ]")]
    public void WhenTheQueryIsInTheSubset_ThenItParses(string text)
    {
        // Act
        var parsed = JsonPath.TryParse(text, out var path, out var error);

        // Assert
        Assert.True(parsed, error);
        Assert.Equal(text, path!.Text);
        Assert.Equal(!text.Contains('*') && !text.Contains('?'), path.IsSingular);
    }

    [Theory]
    [InlineData("a.b", "'$'", 0)]
    [InlineData("$..a", "'..'", 1)]
    [InlineData("$.a[1:2]", "slice", 5)]
    [InlineData("$.a[:2]", "slice", 4)]
    [InlineData("$.a[-1]", "negative index", 4)]
    [InlineData("$.a[0,1]", "union", 5)]
    [InlineData("$.a[?length(@.b) > 1]", "length", 5)]
    [InlineData("$.a[?@.b || @.c]", "'||'", 9)]
    [InlineData("$.a[?'x' || @.c]", "'||'", 9)]
    [InlineData("$.a[?@.b == 1 || @.c == 2]", "'||'", 14)]
    [InlineData("$.a[?!@.b]", "'!'", 5)]
    [InlineData("$.a[?(@.b == 1)]", "parentheses", 5)]
    [InlineData("$.a[?@.b]", "comparison or search()", 5)]
    [InlineData("$.a[?$.b == 1]", "'$' inside a filter", 5)]
    [InlineData("$.a[?@.b == $.c]", "'$' inside a filter", 12)]
    [InlineData("$.a[?@.b == @.c]", "two '@' paths", 12)]
    [InlineData("$.a[?1 == 2]", "'@' path", 10)]
    [InlineData("$.a[?@[*] == 1]", "wildcard", 7)]
    [InlineData("$.a[?@[?@.b == 1] == 1]", "filter inside", 7)]
    [InlineData("$.a[?search(@.m, @.n)]", "string literal", 17)]
    [InlineData("$.a[?search(@.m, '[')]", "compile", 17)]
    [InlineData("$.a[?search(@.m, '(?=a)')]", "compile", 17)]
    [InlineData("$. a", "member name", 2)]
    [InlineData("$.1", "member name", 2)]
    [InlineData("$ ", "blank space", 1)]
    [InlineData("$a", "'.' or '['", 1)]
    [InlineData("$.a[01]", "leading zero", 4)]
    [InlineData("$.a[99999999999]", "too large", 4)]
    [InlineData("$.a[0", "']'", 5)]
    [InlineData("$['a", "without an end", 2)]
    [InlineData("$['a\\x']", "escape", 4)]
    [InlineData("$['a\\\"b']", "escape", 4)]
    [InlineData("$['\\ud800']", "escape", 3)]
    [InlineData("$['\\u12']", "escape", 3)]
    [InlineData("$['a\tb']", "control character", 4)]
    [InlineData("$.a[?@.b == 1e400]", "number", 12)]
    [InlineData("$.a[?@.b == 1e-400]", "number that is not exact", 12)]
    [InlineData("$.a[?@.b == 1e-29]", "number that is not exact", 12)]
    [InlineData("$.a[?@.b == 0.123456789012345678901234567891]", "number that is not exact", 12)]
    [InlineData("$.a[?@.b == 1.]", "number", 12)]
    [InlineData("$.a[?@.b == yes]", "literal", 12)]
    public void WhenTheQueryUsesAnUnsupportedFeature_ThenTheErrorNamesItAndItsPosition(
        string text, string feature, int position)
    {
        // Act
        var parsed = JsonPath.TryParse(text, out var path, out var error);

        // Assert
        Assert.False(parsed);
        Assert.Null(path);
        Assert.StartsWith("The query ", error);
        Assert.Contains(feature, error);
        Assert.Matches($@" at {position}(\.|,)", error);
    }

    [Fact]
    public void WhenTheQueryIsEmpty_ThenTheErrorSaysSo()
    {
        // Act
        var parsed = JsonPath.TryParse("", out _, out var error);

        // Assert
        Assert.False(parsed);
        Assert.Equal("The query is empty.", error);
    }

    [Fact]
    public void WhenNamesContainEscapes_ThenTheyAreUnescaped()
    {
        // Act
        JsonPath.TryParse("$['a\\'b'][\"\\\"\\\\\\/\\b\\f\\n\\r\\t\\u00e9\\ud83d\\ude00\"]", out var path, out _);

        // Assert
        Assert.NotNull(path);
        Assert.Equal(
            ["a'b", "\"\\/\b\f\n\r\t\u00e9\U0001F600"],
            path.Segments.Cast<JsonPathNameSegment>().Select(segment => segment.Name));
    }

    [Theory]
    [InlineData("==", "Equal")]
    [InlineData("!=", "NotEqual")]
    [InlineData("<", "GreaterThan")]
    [InlineData("<=", "GreaterThanOrEqual")]
    [InlineData(">", "LessThan")]
    [InlineData(">=", "LessThanOrEqual")]
    public void WhenTheLiteralComesFirst_ThenTheComparisonIsMirrored(
        string comparisonOperator, string expected)
    {
        // Act
        JsonPath.TryParse($"$[?-1.5e2 {comparisonOperator} @.b]", out var path, out _);

        // Assert
        Assert.NotNull(path);
        var filter = Assert.IsType<JsonPathFilterSegment>(Assert.Single(path.Segments));
        var comparison = Assert.IsType<JsonPathComparison>(Assert.Single(filter.Terms));
        Assert.Equal(expected, comparison.Operator.ToString());
        Assert.Equal(JsonValueKind.Number, comparison.Literal.Kind);
        Assert.Equal(-150m, comparison.Literal.Number);
        Assert.Equal("b", Assert.IsType<JsonPathNameSegment>(Assert.Single(comparison.Path)).Name);
    }
}
