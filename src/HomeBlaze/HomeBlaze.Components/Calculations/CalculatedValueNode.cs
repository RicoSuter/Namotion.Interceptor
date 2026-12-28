namespace HomeBlaze.Components.Calculations;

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

    public bool HasResult { get; private set; }

    public object? Result { get; private set; }

    /// <summary>The number of values in the longest row that the evaluation of the result took.</summary>
    public int RowLength { get; private set; }

    public void SetResult(object? result, int rowLength)
    {
        Result = result;
        RowLength = rowLength;
        HasResult = true;
    }
}
