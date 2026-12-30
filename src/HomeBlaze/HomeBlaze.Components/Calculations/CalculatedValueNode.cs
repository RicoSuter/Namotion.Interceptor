namespace HomeBlaze.Components.Calculations;

/// <summary>What a <see cref="CalculatedValueGraph"/> knows of a calculated value.</summary>
internal sealed class CalculatedValueNode(CalculatedValue value, ParsedCalculation calculation)
{
    public CalculatedValue Value { get; } = value;

    /// <summary>The calculation the whole evaluation uses, also when another thread changes the expression meanwhile.</summary>
    public ParsedCalculation Calculation { get; } = calculation;

    /// <summary>The calculated values its paths lead to, with the names the paths give them, or null before they are resolved.</summary>
    public List<(string Name, CalculatedValueNode Node)>? Uses { get; set; }

    /// <summary>The way from the value back to itself, empty when there is none, or null before it is searched.</summary>
    public string? Circle { get; set; }

    /// <summary>Whether the evaluation has reached the value. Until it is calculated its result is missing.</summary>
    public bool IsEvaluated { get; set; }

    public object? Result { get; set; }
}
