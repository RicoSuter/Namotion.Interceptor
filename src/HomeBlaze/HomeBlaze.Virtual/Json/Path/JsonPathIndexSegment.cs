using System.Text.Json;

namespace HomeBlaze.Virtual.Json.Path;

/// <summary>Selects the item of an array at the given non-negative index.</summary>
internal sealed record JsonPathIndexSegment(int Index) : JsonPathSegment
{
    public override bool TryGetChild(JsonElement value, out JsonElement child)
    {
        if (value.ValueKind == JsonValueKind.Array && Index < value.GetArrayLength())
        {
            child = value[Index];
            return true;
        }

        child = default;
        return false;
    }
}
