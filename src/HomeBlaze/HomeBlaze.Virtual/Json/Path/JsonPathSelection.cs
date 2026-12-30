using System.Text.Json;

namespace HomeBlaze.Virtual.Json.Path;

/// <summary>
/// The values a <see cref="JsonPath"/> selected, in document order. They are only valid as long as the document
/// they were selected from.
/// </summary>
internal readonly struct JsonPathSelection
{
    // A selection of one value by a singular path is held inline, so that it needs no list.
    private readonly JsonElement _value;
    private readonly List<JsonElement>? _values;
    private readonly bool _isOverLimit;

    private static readonly string OverLimitError =
        $"The query selects more than {JsonPath.MaximumSelectedValues} values, the limit of a query.";

    private JsonPathSelection(JsonElement value, List<JsonElement>? values, bool isMissing, bool isOverLimit)
    {
        _value = value;
        _values = values;
        _isOverLimit = isOverLimit;
        IsMissing = isMissing;
    }

    /// <summary>A selection without values from a container that exists.</summary>
    public static JsonPathSelection Empty => default;

    /// <summary>A selection without values because there was nothing to select from.</summary>
    public static JsonPathSelection Missing => new(default, null, true, false);

    /// <summary>A selection without values because the query selects more than <see cref="JsonPath.MaximumSelectedValues"/>.</summary>
    public static JsonPathSelection OverLimit => new(default, null, false, true);

    /// <summary>Why the query failed, such as selecting too many values, or null. A failed selection has no values.</summary>
    public string? Error => _isOverLimit ? OverLimitError : null;

    /// <summary>
    /// True when the first wildcard or filter of the path applies to a value that is missing, null or not an array
    /// or object.
    /// </summary>
    public bool IsMissing { get; }

    /// <summary>The number of selected values.</summary>
    public int Count => _values?.Count ?? (_value.ValueKind == JsonValueKind.Undefined ? 0 : 1);

    /// <summary>The selected value at the given index.</summary>
    public JsonElement this[int index]
    {
        get
        {
            ArgumentOutOfRangeException.ThrowIfNegative(index);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);
            return _values is null ? _value : _values[index];
        }
    }

    public static JsonPathSelection Single(JsonElement value) => new(value, null, false, false);

    public static JsonPathSelection Many(List<JsonElement> values) => new(default, values, false, false);
}
