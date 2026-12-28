using Namotion.Interceptor.Expressions;

namespace Namotion.Interceptor.Expressions.Tests;

public class ParsedExpressionFunctionTests
{
    private static ParsedExpression Parse(string text)
    {
        Assert.True(ParsedExpression.TryParse(text, '/', out var expression, out var error), error);
        return expression;
    }

    private static object? Evaluate(string text, Dictionary<string, object?> values)
    {
        var expression = Parse(text);
        var context = new TestExpressionContext(values);
        return expression.Evaluate(ref context).Value;
    }

    public static TheoryData<string, object?> FunctionRows => new()
    {
        { "max(A, B)", 5 },
        { "min(A, B)", 2 },
        { "max(A, B, C)", 9 },
        { "min(A, B, C)", 2 },
        { "MAX(A, B)", 5 },
        { "Min(A,B)", 2 },
        { "max(0, Grid)", 0m },
        { "max(0, A)", 5 },
        { "min(1, max(0, Share))", 1m },
        { "max(-5, -A)", -5m },
        { "max(A - 4, B * 2)", 4m },
        { "max(Missing ?? 0, -1)", 0m },
        { "max(A, Missing)", null },
        { "min(Missing, A)", null },
        { "max(A, Missing) ?? 0", 0m },
        { "max(A, Text)", null },
        { "max(A, NaN)", null },
        { "max(Interval, 90s)", TimeSpan.FromSeconds(90) },
        { "min(Interval, 90s)", TimeSpan.FromMinutes(1) },
        { "max(Interval, 1)", null },
        { "max('a', 'b')", "b" }
    };

    [Theory]
    [MemberData(nameof(FunctionRows))]
    public void WhenAFunctionIsEvaluated_ThenItChoosesTheOrderedArgument(string text, object? expected)
    {
        // Act
        var result = Evaluate(text, new()
        {
            ["A"] = 5,
            ["B"] = 2,
            ["C"] = 9,
            ["Grid"] = -100,
            ["Share"] = 1.5,
            ["Text"] = "x",
            ["NaN"] = double.NaN,
            ["Interval"] = TimeSpan.FromMinutes(1)
        });

        // Assert
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("max(First, Second)")]
    [InlineData("min(First, Second)")]
    [InlineData("max(First, Second, Third)")]
    public void WhenArgumentsAreEqual_ThenTheFirstIsReturned(string text)
    {
        // Arrange
        object first = 5;
        var values = new Dictionary<string, object?> { ["First"] = first, ["Second"] = 5, ["Third"] = 5.0 };

        // Act
        var result = Evaluate(text, values);

        // Assert
        Assert.Same(first, result);
    }

    [Fact]
    public void WhenArgumentsHaveMixedNumericTypes_ThenTheyCompareNumericallyAndTheChosenValueKeepsItsType()
    {
        // Arrange
        object integer = 3;
        object number = 2.5;
        object single = 0.1f;
        var values = new Dictionary<string, object?> { ["Integer"] = integer, ["Number"] = number, ["Single"] = single, ["Long"] = 7L };

        // Act
        var maximum = Evaluate("max(Number, Integer, Single)", values);
        var minimum = Evaluate("min(Number, Integer, Single)", values);
        var withLiteral = Evaluate("max(Long, 6.5)", values);

        // Assert
        Assert.Same(integer, maximum);
        Assert.Same(single, minimum);
        Assert.Equal(7L, withLiteral);
    }

    [Fact]
    public void WhenArgumentsAreInstants_ThenTheyCompareByInstant()
    {
        // Arrange
        object later = new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.FromHours(2));
        var values = new Dictionary<string, object?>
        {
            ["Earlier"] = new DateTime(2026, 10, 1, 9, 0, 0, DateTimeKind.Utc),
            ["Later"] = later
        };

        // Act
        var result = Evaluate("max(Earlier, Later)", values);

        // Assert
        Assert.Same(later, result);
    }

    [Theory]
    [InlineData("StartsAt == max(StartsAt, '2026-01-01')", true)]
    [InlineData("StartsAt > min(StartsAt, '2026-01-01')", true)]
    [InlineData("StartsAt < max(StartsAt, '2027-01-01')", true)]
    [InlineData("min(StartsAt, '2026-01-01') == '2026-01-01'", true)]
    public void WhenAnArgumentIsATextDate_ThenItComparesWithADate(string text, bool expected)
    {
        // Arrange
        var expression = Parse(text);
        var context = new TestExpressionContext(new() { ["StartsAt"] = new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero) });

        // Act
        var result = expression.EvaluateCondition(ref context);

        // Assert
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("Power > max(Limit, 5)", true)]
    [InlineData("Power > max(Limit, 50)", false)]
    [InlineData("Power > min(a, b)", null)]
    public void WhenAFunctionIsRightOfAComparison_ThenItIsAFunctionAndNoText(string text, bool? expected)
    {
        // Arrange
        var expression = Parse(text);
        var context = new TestExpressionContext(new() { ["Power"] = 10, ["Limit"] = 2 });

        // Act
        var result = expression.EvaluateCondition(ref context);

        // Assert
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("min(A, B/C) + D", new[] { "A", "B/C", "D" })]
    [InlineData("x > max(a, b)", new[] { "x", "a", "b" })]
    [InlineData("max(a, a, b)", new[] { "a", "b" })]
    [InlineData("max(Devices[a,b]/Power, 1)", new[] { "Devices[a,b]/Power" })]
    [InlineData("max(a,b)", new[] { "a", "b" })]
    public void WhenAFunctionHasPathArguments_ThenTheyAreListedAsPaths(string text, string[] expectedPaths)
    {
        // Act
        var expression = Parse(text);

        // Assert
        Assert.Null(expression.SinglePath);
        Assert.Equal(expectedPaths, expression.Paths.ToArray());
    }

    [Theory]
    [InlineData("max > 5", true)]
    [InlineData("max == 6", true)]
    [InlineData("max - MIN == 5", true)]
    public void WhenAPathIsNamedLikeAFunctionWithoutParenthesis_ThenItStaysAPath(string text, bool expected)
    {
        // Arrange
        var expression = Parse(text);
        var context = new TestExpressionContext(new() { ["max"] = 6, ["MIN"] = 1 });

        // Act
        var result = expression.EvaluateCondition(ref context);

        // Assert
        Assert.Equal(expected, result);
        Assert.Contains("max", expression.Paths);
    }

    [Fact]
    public void WhenABareWordNamedLikeAFunctionIsRightOfAComparison_ThenItIsText()
    {
        // Arrange
        var expression = Parse("Mode == max");
        var context = new TestExpressionContext(new() { ["Mode"] = "Max" });

        // Act
        var result = expression.EvaluateCondition(ref context);

        // Assert
        Assert.True(result);
        Assert.Equal(["Mode"], expression.Paths.ToArray());
    }

    [Theory]
    [InlineData("max(a)", "'max' takes two or more arguments at position 0")]
    [InlineData("max()", "'max' takes two or more arguments at position 0")]
    [InlineData("x > MIN( a )", "'MIN' takes two or more arguments at position 4")]
    [InlineData("foo(a, b)", "unknown function 'foo' at position 0")]
    [InlineData("x > average(a, 1)", "unknown function 'average' at position 4")]
    [InlineData("max(a, b", "expected ',' or ')' at position 8")]
    [InlineData("max(a b)", "expected ',' or ')' at position 6")]
    [InlineData("max(a,)", "expected a value after ',' at position 6")]
    [InlineData("max(, a)", "expected a value after '(' at position 4")]
    [InlineData("max(a > b, c)", "expected ',' or ')' at position 6")]
    [InlineData("max (a, b)", "unexpected '(' at position 4")]
    [InlineData("Total (5)", "unexpected '(' at position 6")]
    [InlineData("max(a -, b)", "expected a value after '-' at position 7")]
    public void WhenAFunctionCallIsInvalid_ThenErrorHasMessageAndPosition(string text, string expectedError)
    {
        // Act
        var success = ParsedExpression.TryParse(text, '/', out var expression, out var error);

        // Assert
        Assert.False(success);
        Assert.Null(expression);
        Assert.Equal(expectedError, error);
    }

    [Fact]
    public void WhenFunctionsAreNestedBeyondLimit_ThenReturnsNestingError()
    {
        // Arrange
        var text = string.Concat(Enumerable.Repeat("max(", 40)) + "a";

        // Act
        var success = ParsedExpression.TryParse(text, '/', out _, out var error);

        // Assert
        Assert.False(success);
        Assert.Equal("expression is nested too deeply at position 128", error);
    }

    [Fact]
    public void WhenFunctionsAreNestedWithinLimit_ThenTheExpressionParses()
    {
        // Arrange
        var text = string.Concat(Enumerable.Repeat("max(1, ", 32)) + "2" + new string(')', 32);

        // Act
        var result = Evaluate(text, []);

        // Assert
        Assert.Equal(2m, result);
    }

    [Fact]
    public void WhenAPipeArgumentHoldsCommas_ThenItIsReadAsBefore()
    {
        // Act
        var expression = Parse("Power | format:#,##0.00:a,b | upper");
        var withFunction = Parse("max(a, b) | format:#,##0.00");

        // Assert
        Assert.Equal(["#,##0.00", "a,b"], expression.Pipes[0].Arguments.ToArray());
        Assert.Equal(["#,##0.00"], withFunction.Pipes[0].Arguments.ToArray());
        Assert.Equal(["a", "b"], withFunction.Paths.ToArray());
    }

    [Fact]
    public void WhenACommaStandsOutsideAFunction_ThenItIsPartOfThePath()
    {
        // Act
        var expression = Parse("a,b == 1");

        // Assert
        Assert.Equal(["a,b"], expression.Paths.ToArray());
    }

    [Fact]
    public void WhenAFunctionIsEvaluatedAgain_ThenItAllocatesNothingAndReturnsTheChosenValue()
    {
        // Arrange
        object power = 7400.5;
        var expression = Parse("max(0, Power, Limit)");
        var context = new TestExpressionContext(new() { ["Power"] = power, ["Limit"] = 100 });
        expression.Evaluate(ref context);

        // Act
        var before = GC.GetAllocatedBytesForCurrentThread();
        object? result = null;
        for (var iteration = 0; iteration < 100; iteration++)
        {
            result = expression.Evaluate(ref context).Value;
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        // Assert
        Assert.Same(power, result);
        Assert.Equal(0, allocated);
    }
}
