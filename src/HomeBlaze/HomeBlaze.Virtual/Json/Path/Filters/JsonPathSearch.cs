using System.Collections.Immutable;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HomeBlaze.Virtual.Json.Path.Filters;

/// <summary>The <c>search()</c> function: the value at the path is text that contains a match of the pattern.</summary>
internal sealed record JsonPathSearch(ImmutableArray<JsonPathSegment> Path, Regex Pattern) : JsonPathFilterTerm(Path)
{
    public override bool Matches(JsonElement item) =>
        TryGetValue(item, out var value) &&
        value.ValueKind == JsonValueKind.String &&
        JsonValueConverter.TryGetText(value, out var text, out _) &&
        Pattern.IsMatch(text);
}
