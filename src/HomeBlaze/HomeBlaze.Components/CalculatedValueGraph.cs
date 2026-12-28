namespace HomeBlaze.Components;

/// <summary>
/// The calculated values that an evaluation reaches, each with its error and its result, so that a value which others use several
/// times is calculated once. It follows every path of the expressions from one value to the next, also one in a branch that is not
/// evaluated right now, so that the same expressions always give the same error.
/// </summary>
/// <remarks>
/// For one evaluation and the ones it starts itself. A value that another subject reads must start a graph of its own: that read
/// can run in a dependency recording of its own, or in none, and in a circle it can see a fallback of the other subject, so
/// neither its result nor the sources it recorded hold for the outer evaluation.
/// </remarks>
internal sealed class CalculatedValueGraph
{
    /// <summary>The number of calculated values that can use each other in a row, which bounds the stack of an evaluation.</summary>
    public const int MaximumDepth = 8;

    /// <summary>The error of a value with more than <see cref="MaximumDepth"/> calculated values in a row.</summary>
    public static readonly string TooDeepError = $"uses more than {MaximumDepth} calculated values in a row";

    private readonly Dictionary<CalculatedValue, CalculatedValueNode> _nodes = [];
    private readonly CalculatedValueNode _root;

    /// <summary>Creates the graph of an evaluation.</summary>
    /// <param name="value">The value that is evaluated.</param>
    /// <param name="calculation">Its calculation, which can be another one than the value has.</param>
    public CalculatedValueGraph(CalculatedValue value, ParsedCalculation calculation)
    {
        _root = new CalculatedValueNode(value, calculation);
        _nodes.Add(value, _root);
    }

    /// <summary>
    /// Gets the error of the evaluated value when it uses itself, which names the shortest way back to it such as <c>circular: a -> b -> a</c>,
    /// or too many calculated values in a row, otherwise null. A circle of too many values is such a row. A row
    /// ends at a value on a circle, which is not calculated.
    /// </summary>
    public string? GetError()
    {
        if (FindCircle(_root) is { } circle)
        {
            return $"circular: {circle}";
        }

        return IsRowTooLong() ? TooDeepError : null;
    }

    /// <summary>Gets the result of a value that an evaluation of this graph uses, or null when it is missing.</summary>
    public object? GetResult(CalculatedValue value, CalculatedValueEvaluation reader)
    {
        var node = GetNode(value);
        if (node.HasResult)
        {
            return reader.Enter(value, node.RowLength) is null ? node.Result : null;
        }

        if (node.Calculation.Expression is not { } expression || FindCircle(node) is not null)
        {
            return null;
        }

        // Not kept with an error: each value that reads it must evaluate it again to find that it is on the same circle.
        var result = value.Evaluate(expression, this, out var rowLength, out var error);
        if (error is null)
        {
            node.SetResult(result, rowLength);
        }

        return result;
    }

    /// <summary>Gets the path of a value without its property, which is the name of a block for a value on the same page.</summary>
    public static string GetName(string path) =>
        path.EndsWith(ParsedCalculation.ValuePathEnd, StringComparison.Ordinal) ? path[..^ParsedCalculation.ValuePathEnd.Length] : path;

    private CalculatedValueNode GetNode(CalculatedValue value)
    {
        if (!_nodes.TryGetValue(value, out var node))
        {
            node = new CalculatedValueNode(value, value.GetCalculation());
            _nodes.Add(value, node);
        }

        return node;
    }

    private List<(string Name, CalculatedValueNode Node)> GetUses(CalculatedValueNode node)
    {
        if (node.Uses is not { } uses)
        {
            uses = [];
            foreach (var path in node.Calculation.ValuePaths)
            {
                if (node.Value.FindCalculatedValue(path) is { } used)
                {
                    uses.Add((GetName(path), GetNode(used)));
                }
            }

            node.Uses = uses;
        }

        return uses;
    }

    // A step to the values that the current ones use, each once, leaves none when every row has ended.
    private bool IsRowTooLong()
    {
        var current = new HashSet<CalculatedValueNode> { _root };
        for (var depth = 0; depth < MaximumDepth && current.Count > 0; depth++)
        {
            var next = new HashSet<CalculatedValueNode>();
            foreach (var node in current)
            {
                foreach (var (_, used) in GetUses(node))
                {
                    if (FindCircle(used) is null)
                    {
                        next.Add(used);
                    }
                }
            }

            current = next;
        }

        return current.Count > 0;
    }

    // Gets the shortest way from the node back to it with at most MaximumDepth values, or null.
    private string? FindCircle(CalculatedValueNode node)
    {
        if (!node.IsCircleSearched)
        {
            node.Circle = SearchCircle(node);
            node.IsCircleSearched = true;
        }

        return node.Circle;
    }

    private string? SearchCircle(CalculatedValueNode node)
    {
        if (GetUses(node).Count == 0)
        {
            return null;
        }

        var visited = new HashSet<CalculatedValueNode>();
        var current = new List<Step> { new(node, string.Empty, null) };
        for (var depth = 0; depth < MaximumDepth && current.Count > 0; depth++)
        {
            var next = new List<Step>();
            foreach (var step in current)
            {
                foreach (var (name, used) in GetUses(step.Node))
                {
                    if (ReferenceEquals(used, node))
                    {
                        return GetWay(step, name);
                    }

                    if (visited.Add(used))
                    {
                        next.Add(new Step(used, name, step));
                    }
                }
            }

            current = next;
        }

        return null;
    }

    // The value does not know its own name, so the path that leads back to it names it at both ends.
    private static string GetWay(Step last, string name)
    {
        var way = name;
        for (var step = last; step.Previous is not null; step = step.Previous)
        {
            way = $"{step.Name} -> {way}";
        }

        return $"{name} -> {way}";
    }

    private sealed record Step(CalculatedValueNode Node, string Name, Step? Previous);
}
