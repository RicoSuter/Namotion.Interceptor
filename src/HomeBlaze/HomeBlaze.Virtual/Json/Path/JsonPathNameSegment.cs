namespace HomeBlaze.Virtual.Json.Path;

/// <summary>Selects the member of an object with the given unescaped name.</summary>
internal sealed record JsonPathNameSegment(string Name) : JsonPathSegment;
