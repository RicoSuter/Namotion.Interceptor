namespace HomeBlaze.Virtual.Json.Path;

/// <summary>Selects the item of an array at the given non-negative index.</summary>
internal sealed record JsonPathIndexSegment(int Index) : JsonPathSegment;
