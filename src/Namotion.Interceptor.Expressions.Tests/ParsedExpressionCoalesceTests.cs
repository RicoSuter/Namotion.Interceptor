using System.Collections.Immutable;
using Namotion.Interceptor.Expressions;

namespace Namotion.Interceptor.Expressions.Tests;

public class ParsedExpressionCoalesceTests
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

    public static TheoryData<string, object?> CoalesceRows => new()
    {
        { "A ?? B", 1 },
        { "Missing ?? B", 2 },
        { "Null ?? B", 2 },
        { "False ?? B", false },
        { "Zero ?? B", 0 },
        { "Missing ?? Null ?? 3", 3m },
        { "Missing ?? Null", null },
        { "Missing ?? 'none'", "none" },
        { "Missing ?? A ?? B", 1 },
        { "(A > 5) ?? 'unknown'", false },
        { "(Missing > 5) ?? 'unknown'", "unknown" }
    };

    [Theory]
    [MemberData(nameof(CoalesceRows))]
    public void WhenTheLeftValueIsMissing_ThenTheNextValueIsTaken(string text, object? expected)
    {
        // Act
        var result = Evaluate(text, new() { ["A"] = 1, ["B"] = 2, ["Null"] = null, ["False"] = false, ["Zero"] = 0 });

        // Assert
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("A + Missing ?? 0", 0)]
    [InlineData("A + B ?? 0", 3)]
    [InlineData("Missing ?? 1 + 5", 6)]
    [InlineData("A ?? 1 + 5", 1)]
    [InlineData("Dcw + (Missing ?? 0) + (B ?? 0)", 12)]
    [InlineData("Missing ?? A * 4", 4)]
    public void WhenCoalesceIsMixedWithArithmetic_ThenArithmeticBindsTighter(string text, int expected)
    {
        // Act
        var result = Evaluate(text, new() { ["A"] = 1, ["B"] = 2, ["Dcw"] = 10 });

        // Assert
        Assert.Equal((decimal)expected, Convert.ToDecimal(result));
    }

    [Theory]
    [InlineData("(B1 ?? 0) > 5", null, false)]
    [InlineData("(B1 ?? 0) > 5", 6, true)]
    [InlineData("(B1 ?? 6) > 5", null, true)]
    [InlineData("5 < (B1 ?? 6)", null, true)]
    [InlineData("(B1 ?? 0) == 0", null, true)]
    [InlineData("not (B1 ?? 0) > 5", null, true)]
    [InlineData("(B1 ?? 6) > 5 and (B1 ?? true)", null, true)]
    [InlineData("not (B1 ?? false)", null, true)]
    public void WhenCoalesceIsInParenthesesNextToAComparisonOrCondition_ThenTheChosenValueIsUsed(string text, object? value, bool expected)
    {
        // Arrange
        var expression = Parse(text);
        var context = new TestExpressionContext(new() { ["B1"] = value });

        // Act
        var result = expression.EvaluateCondition(ref context);

        // Assert
        Assert.Equal(expected, result);
    }

    [Fact]
    public void WhenTheLeftValueIsPresent_ThenTheRightSideIsNotRead()
    {
        // Arrange
        var expression = Parse("A ?? B ?? C");
        var calls = new List<string>();
        var context = new RecordingContext(calls, new() { ["A"] = 1 });

        // Act
        var result = expression.Evaluate(ref context);

        // Assert
        Assert.Equal(1, result.Value);
        Assert.Equal(["A"], calls);
    }

    [Fact]
    public void WhenTheLeftValuesAreMissing_ThenTheChainStopsAtTheFirstValue()
    {
        // Arrange
        var expression = Parse("A ?? B ?? C");
        var calls = new List<string>();
        var context = new RecordingContext(calls, new() { ["B"] = 2, ["C"] = 3 });

        // Act
        var result = expression.Evaluate(ref context);

        // Assert
        Assert.Equal(2, result.Value);
        Assert.Equal(["A", "B"], calls);
    }

    [Fact]
    public void WhenCoalesceHasNoSpaces_ThenItParsesLikeWithSpaces()
    {
        // Arrange
        var glued = Parse("B1??0");
        var spaced = Parse("B1 ?? 0");
        var context = new TestExpressionContext([]);

        // Act
        var gluedResult = glued.Evaluate(ref context).Value;
        var spacedResult = spaced.Evaluate(ref context).Value;

        // Assert
        Assert.Equal(["B1"], glued.Paths.ToArray());
        Assert.Equal(spaced.Paths.ToArray(), glued.Paths.ToArray());
        Assert.Equal(0m, gluedResult);
        Assert.Equal(spacedResult, gluedResult);
    }

    [Fact]
    public void WhenAQuestionMarkIsInsideAnIndex_ThenItIsPartOfThePath()
    {
        // Act
        var expression = Parse("Devices[a?b]/Power ?? 0");

        // Assert
        Assert.Equal(["Devices[a?b]/Power"], expression.Paths.ToArray());
    }

    [Theory]
    [InlineData("a ? b", "use '??' for a fallback value at position 2")]
    [InlineData("a ?", "use '??' for a fallback value at position 2")]
    [InlineData("a?b", "use '??' for a fallback value at position 1")]
    [InlineData("a ??", "expected a value after '??' at position 4")]
    [InlineData("a ?? ? b", "expected a value after '??' at position 5")]
    [InlineData("?? a", "expected a value at position 0")]
    [InlineData("a > 1 ?", "use '??' for a fallback value at position 6")]
    public void WhenCoalesceIsIncomplete_ThenErrorHasMessageAndPosition(string text, string expectedError)
    {
        // Act
        var success = ParsedExpression.TryParse(text, '/', out var expression, out var error);

        // Assert
        Assert.False(success);
        Assert.Null(expression);
        Assert.Equal(expectedError, error);
    }

    [Theory]
    [InlineData("B1 ?? 0 > 5", 3)]
    [InlineData("5 < B1 ?? 6", 7)]
    [InlineData("Mode == Target ?? Eco", 15)]
    [InlineData("A ?? B > 5 ?? 0", 2)]
    [InlineData("not B1 ?? false", 7)]
    [InlineData("!B1 ?? false", 4)]
    [InlineData("A ?? B and C", 2)]
    [InlineData("C and A ?? B", 8)]
    [InlineData("A ?? B || C", 2)]
    [InlineData("C or A ?? B", 7)]
    public void WhenCoalesceStandsNextToAComparisonOrCondition_ThenItNeedsParentheses(string text, int position)
    {
        // Act
        var success = ParsedExpression.TryParse(text, '/', out var expression, out var error);

        // Assert
        Assert.False(success);
        Assert.Null(expression);
        Assert.Equal($"put parentheses around the '??' fallback at position {position}", error);
    }

    [Theory]
    [InlineData("Mode == (Target ?? 'Eco')", "Eco", true)]
    [InlineData("Mode == (Target ?? 'Eco')", "Away", false)]
    [InlineData("Mode == (Eco ?? 'Away')", "Away", true)]
    public void WhenTheFallbackOfAComparisonIsInParentheses_ThenTheComparisonUsesTheChosenValue(string text, string mode, bool expected)
    {
        // Arrange
        var expression = Parse(text);
        var context = new TestExpressionContext(new() { ["Mode"] = mode });

        // Act
        var result = expression.EvaluateCondition(ref context);

        // Assert
        Assert.Equal(expected, result);
    }

    [Fact]
    public void WhenABareWordIsInAParenthesizedFallback_ThenItIsAPath()
    {
        // Act
        var expression = Parse("Mode == (Target ?? Eco)");

        // Assert
        Assert.Equal(["Mode", "Target", "Eco"], expression.Paths.ToArray());
    }

    [Fact]
    public void WhenTheFallbackIsATextDate_ThenItComparesWithADate()
    {
        // Arrange
        var expression = Parse("StartsAt > (Missing ?? '2026-01-01')");
        var context = new TestExpressionContext(new() { ["StartsAt"] = new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero) });

        // Act
        var result = expression.EvaluateCondition(ref context);

        // Assert
        Assert.True(result);
    }

    [Fact]
    public void WhenCoalesceIsFollowedByAPipe_ThenThePipeAppliesToTheChosenValue()
    {
        // Act
        var result = Evaluate("Missing ?? 'none' | upper", []);

        // Assert
        Assert.Equal("NONE", result);
    }

    [Fact]
    public void WhenAValueIsChosen_ThenItIsReturnedAsItIsWithoutAllocating()
    {
        // Arrange
        object boxed = 7400.5;
        var expression = Parse("Missing ?? Power ?? 0");
        var context = new TestExpressionContext(new() { ["Power"] = boxed });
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
        Assert.Same(boxed, result);
        Assert.Equal(0, allocated);
    }

    // Records every path it resolves and resolves it from the dictionary.
    private readonly struct RecordingContext(List<string> calls, Dictionary<string, object?> values) : IExpressionContext
    {
        public ExpressionValue ResolvePath(string path)
        {
            calls.Add(path);
            return values.TryGetValue(path, out var value) ? ExpressionValue.FromValue(value) : ExpressionValue.Missing;
        }

        public ExpressionValue ResolveVariable(string variable, string? memberPath) => ExpressionValue.Missing;

        public ExpressionValue ApplyPipe(string name, ImmutableArray<string> arguments, ExpressionValue input) => input;

        public string ToText(ExpressionValue result) => string.Empty;
    }
}
