using System.Collections.Immutable;
using System.Text.Json;
using HomeBlaze.Virtual.Json.Path.Filters;

namespace HomeBlaze.Virtual.Json.Path;

/// <summary>Selects the items of an array or member values of an object that match all terms.</summary>
internal sealed record JsonPathFilterSegment(ImmutableArray<JsonPathFilterTerm> Terms) : JsonPathSegment
{
    public bool Matches(JsonElement item)
    {
        foreach (var term in Terms)
        {
            if (!term.Matches(item))
            {
                return false;
            }
        }

        return true;
    }
}
