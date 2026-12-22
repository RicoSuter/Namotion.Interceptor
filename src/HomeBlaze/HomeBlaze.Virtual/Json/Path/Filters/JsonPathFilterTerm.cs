using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace HomeBlaze.Virtual.Json.Path.Filters;

/// <summary>
/// A condition of a filter on the value at <paramref name="Path"/>, which starts at the filtered item (<c>@</c>)
/// and contains only name and index segments.
/// </summary>
internal abstract record JsonPathFilterTerm(ImmutableArray<JsonPathSegment> Path)
{
    /// <summary>True when the filtered item fulfills the condition.</summary>
    public abstract bool Matches(JsonElement item);

    protected bool TryGetValue(JsonElement item, out JsonElement value)
    {
        value = item;
        foreach (var segment in Path)
        {
            if (!segment.TryGetChild(value, out value))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Reads a string value. False when it has an unpaired surrogate escape and so cannot be read.</summary>
    protected static bool TryGetText(JsonElement value, [NotNullWhen(true)] out string? text)
    {
        try
        {
            text = value.GetString()!;
            return true;
        }
        catch (InvalidOperationException)
        {
            text = null;
            return false;
        }
    }

    /// <summary>Compares a string value with a text without allocating. False when the value cannot be read.</summary>
    protected static bool IsSameText(JsonElement value, string? text)
    {
        try
        {
            return value.ValueEquals(text);
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }
}
