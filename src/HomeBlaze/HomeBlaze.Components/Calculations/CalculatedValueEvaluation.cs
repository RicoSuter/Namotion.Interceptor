using HomeBlaze.Services;
using Namotion.Interceptor.Expressions;

namespace HomeBlaze.Components.Calculations;

/// <summary>
/// The evaluation of a <see cref="CalculatedValue"/> that runs on this thread, inside the one that reads it. A value that is read
/// again while it is evaluated is on a circle, whatever subjects the circle leads through: every calculated value on it is
/// missing, and the read returns instead of overflowing the stack.
/// </summary>
internal sealed class CalculatedValueEvaluation
{
    [ThreadStatic]
    private static CalculatedValueEvaluation? _innermost;

    private readonly CalculatedValue _value;
    private readonly CalculatedValueEvaluation? _outer;
    private readonly int _depth;
    private int _greatestDepth;
    private string? _error;

    private CalculatedValueEvaluation(CalculatedValue value, CalculatedValueEvaluation? outer)
    {
        _value = value;
        _outer = outer;
        _depth = _greatestDepth = outer is null ? 1 : outer._depth + 1;
    }

    /// <summary>The path that is read right now.</summary>
    public string? CurrentPath { get; set; }

    /// <summary>Evaluates an expression in the place of the value.</summary>
    /// <param name="value">The value, from whose page the paths resolve.</param>
    /// <param name="expression">The expression.</param>
    /// <param name="graph">The graph of the calculated values that the expression uses, or null when it uses none.</param>
    /// <param name="resolver">The resolver of the paths.</param>
    /// <param name="rowLength">The number of values in the longest row that the evaluation took, also through other subjects.</param>
    /// <param name="error">The error when the evaluation reads the value again or too many calculated values in a row, otherwise null.
    /// The result is then missing.</param>
    public static ExpressionValue Evaluate(
        CalculatedValue value,
        ParsedExpression expression,
        CalculatedValueGraph? graph,
        SubjectPathResolver resolver,
        out int rowLength,
        out string? error)
    {
        var outer = _innermost;
        rowLength = 1;
        error = outer?.Enter(value, rowLength);
        if (error is not null)
        {
            return ExpressionValue.Missing;
        }

        var evaluation = new CalculatedValueEvaluation(value, outer);
        _innermost = evaluation;
        try
        {
            var context = new CalculatedValueContext(resolver, value, graph, evaluation);
            var result = expression.EvaluateWithoutPipes(ref context);
            rowLength = evaluation._greatestDepth - evaluation._depth + 1;
            error = evaluation._error;
            return error is null ? result : ExpressionValue.Missing;
        }
        finally
        {
            _innermost = outer;
        }
    }

    /// <summary>
    /// Counts a value that this evaluation, the innermost one, reads, with the row below it when its result is reused, so that the
    /// limit does not depend on the order in which values are read. Returns the error of a circle or of too many values, or null.
    /// </summary>
    // An error is also the one of the evaluations that lead to it: those of the circle, or all of them when there are too many.
    public string? Enter(CalculatedValue value, int rowLength)
    {
        CalculatedValueEvaluation? first = this;
        while (first is not null && !ReferenceEquals(first._value, value))
        {
            first = first._outer;
        }

        if (first is null && _depth + rowLength <= CalculatedValueGraph.MaximumDepth)
        {
            for (var evaluation = this; evaluation is not null; evaluation = evaluation._outer)
            {
                evaluation._greatestDepth = Math.Max(evaluation._greatestDepth, _depth + rowLength);
            }

            return null;
        }

        var error = first is null ? CalculatedValueGraph.TooDeepError : $"circular: {GetWay(first)} uses this value";
        for (var evaluation = this; evaluation is not null; evaluation = evaluation._outer)
        {
            evaluation._error = error;
            if (ReferenceEquals(evaluation, first))
            {
                break;
            }
        }

        return error;
    }

    private string GetWay(CalculatedValueEvaluation first)
    {
        var way = CurrentPath!;
        for (var evaluation = this; !ReferenceEquals(evaluation, first);)
        {
            evaluation = evaluation._outer!;
            way = $"{ParsedCalculation.GetName(evaluation.CurrentPath!)} -> {way}";
        }

        return way;
    }
}
