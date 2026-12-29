using System.Collections.Immutable;
using HomeBlaze.Services.Display;
using Namotion.Interceptor.Expressions;

namespace HomeBlaze.Components.Calculations;

/// <summary>The expression of a <see cref="CalculatedValue"/>, parsed once per text.</summary>
/// <param name="Text">The text as written.</param>
/// <param name="Expression">The expression, or null when the text is empty or has an error.</param>
/// <param name="ValuePaths">The paths of the expression that may lead to the value of a calculated value.</param>
/// <param name="Error">What is wrong with the text, or null, also for an empty one.</param>
internal sealed record ParsedCalculation(string? Text, ParsedExpression? Expression, ImmutableArray<string> ValuePaths, string? Error)
{
    private const string ValuePathEnd = "/" + nameof(CalculatedValue.Value);

    /// <summary>Gets the path of a value without its property, which is the name of a block for a value on the same page.</summary>
    public static string GetName(string path) =>
        path.EndsWith(ValuePathEnd, StringComparison.Ordinal) ? path[..^ValuePathEnd.Length] : path;

    public static ParsedCalculation Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return new ParsedCalculation(text, null, [], null);
        }

        if (!ParsedExpression.TryParse(text, ExpressionDisplay.PathSeparator, out var expression, out var error))
        {
            return new ParsedCalculation(text, null, [], error);
        }

        return ExpressionDisplay.Check(expression, ExpressionUse.CalculatedValue) is { } checkError
            ? new ParsedCalculation(text, null, [], checkError)
            : new ParsedCalculation(text, expression, [.. expression.Paths.Where(MayLeadToValue)], null);
    }

    // Without a page a bare name is a property of the calculated value itself.
    private static bool MayLeadToValue(string path) =>
        path == nameof(CalculatedValue.Value) || path.EndsWith(ValuePathEnd, StringComparison.Ordinal);
}
