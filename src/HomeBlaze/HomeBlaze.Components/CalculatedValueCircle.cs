namespace HomeBlaze.Components;

/// <summary>
/// Follows the expressions of calculated values from one to the next. It takes every path of them, also one in a branch that is
/// not evaluated right now, so that the same expressions always give the same answer.
/// </summary>
internal static class CalculatedValueCircle
{
    /// <summary>
    /// The number of calculated values that can use each other in a row. It bounds the stack of an evaluation and its time,
    /// which grows with each value that uses another one several times.
    /// </summary>
    public const int MaximumDepth = 16;

    /// <summary>The error of a value with more than <see cref="MaximumDepth"/> calculated values in a row.</summary>
    public static readonly string TooDeepError = $"uses more than {MaximumDepth} calculated values in a row";

    /// <summary>
    /// Gets the error of a value that uses itself, which names the way back to it such as <c>circular: a -> b -> a</c>, or of one
    /// that uses too many calculated values in a row, otherwise null.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <param name="calculation">The calculation of the value.</param>
    public static string? GetError(CalculatedValue value, ParsedCalculation calculation)
    {
        if (calculation.ValuePaths.IsEmpty)
        {
            return null;
        }

        var visited = new HashSet<CalculatedValue>();
        var current = new List<Step> { new(value, string.Empty, null) };
        for (var depth = 0; depth < MaximumDepth; depth++)
        {
            var next = new List<Step>();
            foreach (var step in current)
            {
                foreach (var path in (step.Previous is null ? calculation : step.Value.GetCalculation()).ValuePaths)
                {
                    if (step.Value.FindCalculatedValue(path) is not { } used)
                    {
                        continue;
                    }

                    if (ReferenceEquals(used, value))
                    {
                        return $"circular: {GetWay(step, GetName(path))}";
                    }

                    if (visited.Add(used))
                    {
                        next.Add(new Step(used, GetName(path), step));
                    }
                }
            }

            if (next.Count == 0)
            {
                return null;
            }

            current = next;
        }

        return TooDeepError;
    }

    /// <summary>Gets the path of a value without its property, which is the name of a block for a value on the same page.</summary>
    public static string GetName(string path) =>
        path.EndsWith(ParsedCalculation.ValuePathEnd, StringComparison.Ordinal) ? path[..^ParsedCalculation.ValuePathEnd.Length] : path;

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

    private sealed record Step(CalculatedValue Value, string Name, Step? Previous);
}
