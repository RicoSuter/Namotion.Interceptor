namespace Namotion.Interceptor.Expressions;

/// <summary>
/// Evaluates nodes with a context taken by reference. A switch over the node types instead of virtual methods keeps the
/// generic context a struct without boxing and needs no generic virtual dispatch under Native AOT.
/// </summary>
internal static class ExpressionEvaluator
{
    public static ExpressionValue Evaluate<TContext>(ExpressionNode node, ref TContext context)
        where TContext : struct, IExpressionContext
    {
        switch (node)
        {
            case LiteralNode literal:
                return ExpressionValue.FromValue(literal.Value);

            case PathNode path:
                return path.Variable is { } variable
                    ? context.ResolveVariable(variable, path.MemberPath)
                    : context.ResolvePath(path.Path);

            case ArithmeticNode arithmetic:
                return EvaluateArithmetic(arithmetic, ref context);

            case NegationNode negation:
                return ExpressionValue.FromValue(
                    Evaluate(negation.Operand, ref context).Value is { } value ? ExpressionArithmetic.Negate(value) : null);

            case RoundNode round:
                return ExpressionValue.FromValue(
                    Evaluate(round.Operand, ref context).Value is { } number ? ExpressionArithmetic.Round(number, round.Digits) : null);

            case CoalesceNode or FunctionNode:
                return EvaluateOperand(node, ref context, out _);

            default:
                return ExpressionValue.FromBoolean(EvaluateTruth(node, ref context));
        }
    }

    private static ExpressionValue EvaluateArithmetic<TContext>(ArithmeticNode node, ref TContext context)
        where TContext : struct, IExpressionContext
    {
        var left = Evaluate(node.Left, ref context).Value;
        if (left is null)
        {
            return ExpressionValue.Missing;
        }

        var right = Evaluate(node.Right, ref context).Value;
        if (right is null)
        {
            return ExpressionValue.Missing;
        }

        return ExpressionValue.FromValue(ExpressionArithmetic.Apply(node.Operator, left, right));
    }

    // Gives the literal the value comes from, also through '??' and min or max, so that a comparison uses the conversions
    // of the literal done once at parsing, as in "T > B ?? '2024-01-01'"; null for a value that comes from no literal.
    private static ExpressionValue EvaluateOperand<TContext>(ExpressionNode node, ref TContext context, out LiteralNode? literal)
        where TContext : struct, IExpressionContext
    {
        switch (node)
        {
            case LiteralNode literalNode:
                literal = literalNode;
                return ExpressionValue.FromValue(literalNode.Value);

            case CoalesceNode coalesce:
                // The right side is not read when the left one has a value.
                var left = EvaluateOperand(coalesce.Left, ref context, out literal);
                return left.IsMissing ? EvaluateOperand(coalesce.Right, ref context, out literal) : left;

            case FunctionNode function:
                return EvaluateFunction(function, ref context, out literal);

            default:
                literal = null;
                return Evaluate(node, ref context);
        }
    }

    // Each argument is compared with the value chosen so far, so a tie keeps the earlier argument. A missing argument or a
    // pair without an order makes the result missing, and the later arguments are not read.
    private static ExpressionValue EvaluateFunction<TContext>(FunctionNode node, ref TContext context, out LiteralNode? literal)
        where TContext : struct, IExpressionContext
    {
        var arguments = node.Arguments;
        var chosen = EvaluateOperand(arguments[0], ref context, out literal);
        if (chosen.Value is not { } chosenValue)
        {
            literal = null;
            return ExpressionValue.Missing;
        }

        var isMaximum = node.Function == ExpressionFunction.Maximum;
        for (var index = 1; index < arguments.Length; index++)
        {
            var candidate = EvaluateOperand(arguments[index], ref context, out var candidateLiteral);
            if (candidate.Value is not { } candidateValue ||
                ExpressionComparer.Compare(candidateValue, GetConverted(candidateLiteral), chosenValue, GetConverted(literal), isEquality: false) is not { } order)
            {
                literal = null;
                return ExpressionValue.Missing;
            }

            if (isMaximum ? order > 0 : order < 0)
            {
                chosen = candidate;
                chosenValue = candidateValue;
                literal = candidateLiteral;
            }
        }

        return chosen;
    }

    private static ConvertedLiteral GetConverted(LiteralNode? literal) => literal?.Converted ?? default;

    /// <summary>Evaluates a node as a condition: true, false, or null for unknown.</summary>
    public static bool? EvaluateTruth<TContext>(ExpressionNode node, ref TContext context)
        where TContext : struct, IExpressionContext
    {
        switch (node)
        {
            case NotNode notNode:
                return !EvaluateTruth(notNode.Operand, ref context);

            case AndNode andNode:
                return EvaluateAnd(andNode, ref context);

            case OrNode orNode:
                return EvaluateOr(orNode, ref context);

            case ComparisonNode comparison:
                return Compare(comparison, ref context);

            default:
                return EvaluateOperandTruth(node, ref context);
        }
    }

    private static bool? EvaluateAnd<TContext>(AndNode node, ref TContext context)
        where TContext : struct, IExpressionContext
    {
        // False wins over unknown, so the right side is not read when the left one is false.
        var left = EvaluateTruth(node.Left, ref context);
        if (left == false)
        {
            return false;
        }

        var right = EvaluateTruth(node.Right, ref context);
        if (right == false)
        {
            return false;
        }

        return left == true && right == true ? true : null;
    }

    private static bool? EvaluateOr<TContext>(OrNode node, ref TContext context)
        where TContext : struct, IExpressionContext
    {
        // True wins over unknown, so the right side is not read when the left one is true.
        var left = EvaluateTruth(node.Left, ref context);
        if (left == true)
        {
            return true;
        }

        var right = EvaluateTruth(node.Right, ref context);
        if (right == true)
        {
            return true;
        }

        return left == false && right == false ? false : null;
    }

    // A bare operand is true only when it is the boolean true, and unknown when its value is missing.
    private static bool? EvaluateOperandTruth<TContext>(ExpressionNode node, ref TContext context)
        where TContext : struct, IExpressionContext
    {
        return Evaluate(node, ref context).Value switch
        {
            bool boolean => boolean,
            null => null,
            _ => false
        };
    }

    private static bool? Compare<TContext>(ComparisonNode node, ref TContext context)
        where TContext : struct, IExpressionContext
    {
        // == and != with the literal null test for a missing value and are never unknown; other operators with null are unknown.
        if (node.Left is LiteralNode { Value: null })
        {
            return CompareWithMissing(node.Operator, node.Right, ref context);
        }

        if (node.Right is LiteralNode { Value: null })
        {
            return CompareWithMissing(node.Operator, node.Left, ref context);
        }

        var left = EvaluateOperand(node.Left, ref context, out var leftLiteral).Value;
        var right = EvaluateOperand(node.Right, ref context, out var rightLiteral).Value;
        if (left is null || right is null)
        {
            return null;
        }

        if (ExpressionComparer.Compare(left, GetConverted(leftLiteral), right, GetConverted(rightLiteral), node.IsEquality) is not { } order)
        {
            return null;
        }

        return ApplyOperator(node.Operator, order);
    }

    private static bool? CompareWithMissing<TContext>(ComparisonOperator comparisonOperator, ExpressionNode other, ref TContext context)
        where TContext : struct, IExpressionContext
    {
        var isMissing = Evaluate(other, ref context).Value is null;
        return comparisonOperator switch
        {
            ComparisonOperator.Equal => isMissing,
            ComparisonOperator.NotEqual => !isMissing,
            _ => null
        };
    }

    private static bool ApplyOperator(ComparisonOperator comparisonOperator, int order) => comparisonOperator switch
    {
        ComparisonOperator.Equal => order == 0,
        ComparisonOperator.NotEqual => order != 0,
        ComparisonOperator.Less => order < 0,
        ComparisonOperator.LessOrEqual => order <= 0,
        ComparisonOperator.Greater => order > 0,
        _ => order >= 0
    };
}
