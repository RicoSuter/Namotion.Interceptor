namespace HomeBlaze.Components;

/// <summary>What a <see cref="CalculatedValueGraph"/> knows of a calculated value.</summary>
internal sealed class CalculatedValueNode(CalculatedValue value, ParsedCalculation calculation)
{
    public CalculatedValue Value { get; } = value;

    /// <summary>The calculation the whole evaluation uses, also when another thread changes the expression meanwhile.</summary>
    public ParsedCalculation Calculation { get; } = calculation;

    /// <summary>The calculated values its paths lead to, with the names the paths give them, or null before they are resolved.</summary>
    public List<(string Name, CalculatedValueNode Node)>? Uses { get; set; }

    public bool IsCircleSearched { get; set; }

    /// <summary>The way from the value back to itself, or null.</summary>
    public string? Circle { get; set; }

    /// <summary>The number of values in the longest row that starts at the value, at most <see cref="RowLimit"/>.</summary>
    public int RowLength { get; set; }

    /// <summary>The longest row that was searched for, 0 before the first search.</summary>
    public int RowLimit { get; set; }

    public bool HasResult { get; private set; }

    public object? Result { get; private set; }

    public void SetResult(object? result)
    {
        Result = result;
        HasResult = true;
    }
}
