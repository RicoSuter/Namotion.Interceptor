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
    private JsonPath(string text, ImmutableArray<JsonPathSegment> segments)
    {
        Text = text;
        Segments = segments;
        IsSingular = segments.All(segment => segment is JsonPathNameSegment or JsonPathIndexSegment);
    }

    /// <summary>The query as it was written.</summary>
    public string Text { get; }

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
            path = new JsonPath(text, JsonPathParser.Parse(text));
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
    /// comparisons of texts allocate per compared value.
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
        Collect(value, index, values);
        return JsonPathSelection.Many(values);
    }

    private void Collect(JsonElement value, int index, List<JsonElement> values)
    {
        if (index == Segments.Length)
        {
            values.Add(value);
            return;
        }

        switch (Segments[index])
        {
            case JsonPathWildcardSegment:
                CollectChildren(value, null, index + 1, values);
                break;

            case JsonPathFilterSegment filter:
                CollectChildren(value, filter, index + 1, values);
                break;

            case var segment:
                if (segment.TryGetChild(value, out var child))
                {
                    Collect(child, index + 1, values);
                }

                break;
        }
    }

    private void CollectChildren(JsonElement value, JsonPathFilterSegment? filter, int index, List<JsonElement> values)
    {
        if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in value.EnumerateArray())
            {
                if (filter is null || filter.Matches(item))
                {
                    Collect(item, index, values);
                }
            }
        }
        else if (value.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in value.EnumerateObject())
            {
                if (filter is null || filter.Matches(property.Value))
                {
                    Collect(property.Value, index, values);
                }
            }
        }
    }
}
