using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using HomeBlaze.Virtual.Json.Path.Parsing;

namespace HomeBlaze.Virtual.Json.Path;

/// <summary>
/// A parsed query in a subset of JSONPath (RFC 9535): the root <c>$</c>, members by name, non-negative indexes,
/// wildcards and filters of comparisons and <c>search()</c> calls joined with <c>&amp;&amp;</c>.
/// </summary>
internal sealed class JsonPath
{
    /// <summary>The most values one query may select. A query that selects more fails with <see cref="JsonPathSelection.Error"/>.</summary>
    public const int MaximumSelectedValues = 10_000;

    private JsonPath(ImmutableArray<JsonPathSegment> segments)
    {
        Segments = segments;
        IsSingular = segments.All(segment => segment is JsonPathNameSegment or JsonPathIndexSegment);
    }

    /// <summary>The steps of the query after the root, in order.</summary>
    public ImmutableArray<JsonPathSegment> Segments { get; }

    /// <summary>True when the path has no wildcard and no filter, so it selects at most one value.</summary>
    public bool IsSingular { get; }

    /// <summary>
    /// Parses a query. When it is not in the subset, returns false and an error that names the problem and its
    /// zero-based character position.
    /// </summary>
    public static bool TryParse(
        string text,
        [NotNullWhen(true)] out JsonPath? path,
        [NotNullWhen(false)] out string? error)
    {
        try
        {
            path = new JsonPath(JsonPathParser.Parse(text));
            error = null;
            return true;
        }
        catch (FormatException exception)
        {
            path = null;
            error = exception.Message;
            return false;
        }
    }

    /// <summary>
    /// Selects the values of the query from <paramref name="root"/>, in document order. <c>search()</c> and order
    /// comparisons of texts allocate per compared value. Stops collecting when more than
    /// <see cref="MaximumSelectedValues"/> values are selected and then returns a selection with an
    /// <see cref="JsonPathSelection.Error"/>.
    /// </summary>
    public JsonPathSelection Select(JsonElement root)
    {
        // Up to the first wildcard or filter there is at most one value, so no list is needed yet.
        var value = root;
        var index = 0;
        for (; index < Segments.Length && Segments[index] is JsonPathNameSegment or JsonPathIndexSegment; index++)
        {
            if (!Segments[index].TryGetChild(value, out value))
            {
                return IsSingular ? JsonPathSelection.Empty : JsonPathSelection.Missing;
            }
        }

        if (index == Segments.Length)
        {
            return JsonPathSelection.Single(value);
        }

        if (value.ValueKind is not (JsonValueKind.Array or JsonValueKind.Object))
        {
            return JsonPathSelection.Missing;
        }

        var values = new List<JsonElement>();
        return TryCollect(value, index, values) ? JsonPathSelection.Many(values) : JsonPathSelection.OverLimit;
    }

    private bool TryCollect(JsonElement value, int index, List<JsonElement> values)
    {
        if (index == Segments.Length)
        {
            if (values.Count == MaximumSelectedValues)
            {
                return false;
            }

            values.Add(value);
            return true;
        }

        return Segments[index] switch
        {
            JsonPathWildcardSegment => TryCollectChildren(value, null, index + 1, values),
            JsonPathFilterSegment filter => TryCollectChildren(value, filter, index + 1, values),
            var segment => !segment.TryGetChild(value, out var child) || TryCollect(child, index + 1, values)
        };
    }

    private bool TryCollectChildren(JsonElement value, JsonPathFilterSegment? filter, int index, List<JsonElement> values)
    {
        if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in value.EnumerateArray())
            {
                if (!TryCollectChild(item, filter, index, values))
                {
                    return false;
                }
            }
        }
        else if (value.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in value.EnumerateObject())
            {
                if (!TryCollectChild(property.Value, filter, index, values))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private bool TryCollectChild(JsonElement child, JsonPathFilterSegment? filter, int index, List<JsonElement> values) =>
        (filter is not null && !filter.Matches(child)) || TryCollect(child, index, values);
}
