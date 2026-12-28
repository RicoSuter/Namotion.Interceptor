using System.Globalization;

namespace Namotion.Interceptor.Expressions.Tests;

public class ParsedExpressionRoundTests
{
    private static ParsedExpression Parse(string text)
    {
        Assert.True(ParsedExpression.TryParse(text, '/', out var expression, out var error), error);
        return expression;
    }

    private static object? Evaluate(string text, object? x)
    {
        var expression = Parse(text);
        var context = new TestExpressionContext(new() { ["X"] = x });
        return expression.Evaluate(ref context).Value;
    }

    private static string? ToText(object? value) => Convert.ToString(value, CultureInfo.InvariantCulture);

    [Theory]
    [InlineData("round(242.56)", "243")]
    [InlineData("ROUND( 242.56 , 1 )", "242.6")]
    [InlineData("round(0.5)", "1")]
    [InlineData("round(-0.5)", "-1")]
    [InlineData("round(2.5)", "3")]
    [InlineData("round(2.675, 2)", "2.68")]
    [InlineData("round(1.5, 2)", "1.5")]
    [InlineData("round(1.996, 2)", "2")]
    [InlineData("round(-0.4)", "0")]
    [InlineData("round(1.00000000005, 10)", "1.0000000001")]
    [InlineData("round(1234, 0)", "1234")]
    [InlineData("round(1.25 * 3, 1) + 1", "4.8")]
    [InlineData("round(Missing ?? 1.6)", "2")]
    [InlineData("max(round(1.6), round(2.4))", "2")]
    public void WhenANumberIsRounded_ThenHalvesRoundAwayFromZero(string text, string expected)
    {
        // Act
        var result = Evaluate(text, null);

        // Assert
        Assert.Equal(expected, ToText(result));
    }

    [Theory]
    [InlineData(2.675, 2, "2.68")]
    [InlineData(-2.675, 2, "-2.68")]
    [InlineData(1.005, 2, "1.01")]
    [InlineData(0.5, 0, "1")]
    [InlineData(-0.5, 0, "-1")]
    [InlineData(0.49999999999999994, 0, "0")]
    [InlineData(-0.4, 0, "0")]
    [InlineData(-0.0, 0, "0")]
    [InlineData(1e-300, 10, "0")]
    [InlineData(1.5, 2, "1.5")]
    [InlineData(1234567890123.4565, 3, "1234567890123.457")]
    [InlineData(123456789012.34567, 10, "123456789012.34567")]
    public void WhenADoubleIsRounded_ThenItRoundsTheDigitsItIsWrittenWith(double value, int digits, string expected)
    {
        // Act
        var result = Evaluate($"round(X, {digits})", value);

        // Assert
        Assert.Equal(expected, ToText(result));
    }

    [Fact]
    public void WhenAFloatIsRounded_ThenItRoundsTheDigitsItIsWrittenWith()
    {
        // Act
        var result = Evaluate("round(X, 2)", 2.675f);
        var unchanged = Evaluate("round(X, 5)", 0.1f);

        // Assert
        Assert.Equal("2.68", ToText(result));
        Assert.Equal("0.1", ToText(unchanged));
    }

    [Fact]
    public void WhenADecimalIsRounded_ThenItHasNoTrailingZerosAndNoNegativeZero()
    {
        // Act
        var result = Evaluate("round(X, 3)", 1.50000m);
        var negative = Evaluate("round(X)", -0.40m);

        // Assert
        Assert.Equal("1.5", ToText(result));
        Assert.Equal(0m, negative);
        Assert.False(decimal.IsNegative((decimal)negative!));
    }

    [Fact]
    public void WhenANumberIsTooLargeToHaveTheDigits_ThenItStaysAsItIs()
    {
        // Act
        var large = Evaluate("round(X, 10)", 1e300);
        var largeDecimal = Evaluate("round(X, 10)", decimal.MaxValue);
        var integer = Evaluate("round(X, 10)", ulong.MaxValue);

        // Assert
        Assert.Equal(1e300, large);
        Assert.Equal(decimal.MaxValue, largeDecimal);
        Assert.Equal(ulong.MaxValue, integer);
    }

    public static TheoryData<object?> ValuesThatAreNoNumber =>
    [
        null, double.NaN, double.PositiveInfinity, float.NaN, float.NegativeInfinity,
        "5", true, DayOfWeek.Monday, TimeSpan.FromSeconds(1.5), new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc)
    ];

    [Theory]
    [MemberData(nameof(ValuesThatAreNoNumber))]
    public void WhenTheValueIsMissingOrNoNumber_ThenTheResultIsMissing(object? value)
    {
        // Act
        var result = Evaluate("round(X, 1)", value);

        // Assert
        Assert.Null(result);
    }

    [Theory]
    [InlineData("X > round(2.4)", true)]
    [InlineData("X == round(2.2, 1)", true)]
    [InlineData("round(X) == 2", true)]
    public void WhenARoundedLiteralIsCompared_ThenTheRoundedValueIsCompared(string text, bool expected)
    {
        // Arrange
        var expression = Parse(text);
        var context = new TestExpressionContext(new() { ["X"] = 2.2 });

        // Act
        var result = expression.EvaluateCondition(ref context);

        // Assert
        Assert.Equal(expected, result);
    }

    [Fact]
    public void WhenAPathIsRounded_ThenItIsListedAsAPathAndTheExpressionIsNoSinglePath()
    {
        // Act
        var expression = Parse("round(Meter/Power, 1)");

        // Assert
        Assert.Null(expression.SinglePath);
        Assert.Equal(["Meter/Power"], expression.Paths.ToArray());
    }

    [Theory]
    [InlineData("round()", "'round' takes one or two arguments at position 0")]
    [InlineData("x > Round(a, 1, 2)", "'Round' takes one or two arguments at position 4")]
    [InlineData("round(a, b)", "the digits of 'round' must be a whole number from 0 to 10 at position 9")]
    [InlineData("round(a, -1)", "the digits of 'round' must be a whole number from 0 to 10 at position 9")]
    [InlineData("round(a, 11)", "the digits of 'round' must be a whole number from 0 to 10 at position 9")]
    [InlineData("round(a, 1.5)", "the digits of 'round' must be a whole number from 0 to 10 at position 9")]
    [InlineData("round(a, 1 + 1)", "the digits of 'round' must be a whole number from 0 to 10 at position 9")]
    [InlineData("round(a, '1')", "the digits of 'round' must be a whole number from 0 to 10 at position 9")]
    [InlineData("round(a, null)", "the digits of 'round' must be a whole number from 0 to 10 at position 9")]
    [InlineData("round(a, 1e30)", "the digits of 'round' must be a whole number from 0 to 10 at position 9")]
    [InlineData("round(a,)", "expected a value after ',' at position 8")]
    [InlineData("round (a)", "unexpected '(' at position 6")]
    public void WhenACallOfRoundIsInvalid_ThenErrorHasMessageAndPosition(string text, string expectedError)
    {
        // Act
        var success = ParsedExpression.TryParse(text, '/', out var expression, out var error);

        // Assert
        Assert.False(success);
        Assert.Null(expression);
        Assert.Equal(expectedError, error);
    }

    [Fact]
    public void WhenADoubleIsRoundedAgain_ThenItAllocatesOnlyTheBoxedResult()
    {
        // Arrange
        var expression = Parse("round(X, 1)");
        var context = new TestExpressionContext(new() { ["X"] = 242.56 });
        expression.Evaluate(ref context);
        var beforeBox = GC.GetAllocatedBytesForCurrentThread();
        object box = 242.6m;
        var boxSize = GC.GetAllocatedBytesForCurrentThread() - beforeBox;

        // Act
        var before = GC.GetAllocatedBytesForCurrentThread();
        object? result = null;
        for (var iteration = 0; iteration < 100; iteration++)
        {
            result = expression.Evaluate(ref context).Value;
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        // Assert
        Assert.Equal(box, result);
        Assert.Equal(100 * boxSize, allocated);
    }
}
