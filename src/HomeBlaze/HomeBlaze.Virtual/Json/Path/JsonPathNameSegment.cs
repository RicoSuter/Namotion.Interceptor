using System.Text.Json;

namespace HomeBlaze.Virtual.Json.Path;

/// <summary>Selects the member of an object with the given unescaped name.</summary>
internal sealed record JsonPathNameSegment(string Name) : JsonPathSegment
{
    public override bool TryGetChild(JsonElement value, out JsonElement child)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            // Not TryGetProperty, which takes the last of duplicate names.
            foreach (var property in value.EnumerateObject())
            {
                if (property.NameEquals(Name))
                {
                    child = property.Value;
                    return true;
                }
            }
        }

        child = default;
        return false;
    }
}
