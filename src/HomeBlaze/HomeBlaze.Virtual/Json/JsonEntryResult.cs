namespace HomeBlaze.Virtual.Json;

/// <summary>What the query of a JSON entry gives for one answer.</summary>
/// <param name="Value">The value, or null when the field is missing, null or not usable.</param>
/// <param name="Error">Why the answer gives no usable value, or null.</param>
internal sealed record JsonEntryResult(object? Value, string? Error)
{
    /// <summary>The result without an answer: no value and no error.</summary>
    public static readonly JsonEntryResult Empty = new(null, null);
}
