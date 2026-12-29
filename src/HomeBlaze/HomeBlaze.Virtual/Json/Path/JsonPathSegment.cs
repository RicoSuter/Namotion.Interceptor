using System.Text.Json;

namespace HomeBlaze.Virtual.Json.Path;

/// <summary>One step of a <see cref="JsonPath"/>.</summary>
internal abstract record JsonPathSegment
{
    /// <summary>
    /// Gets the one value this step selects from <paramref name="value"/>. Only name and index segments support this.
    /// </summary>
    public virtual bool TryGetChild(JsonElement value, out JsonElement child) =>
        throw new InvalidOperationException($"{GetType().Name} does not select a single value.");
}
