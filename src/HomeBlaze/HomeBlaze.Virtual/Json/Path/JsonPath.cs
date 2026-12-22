using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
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
}
