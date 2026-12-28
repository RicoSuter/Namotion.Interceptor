using System.Text.Json;

namespace HomeBlaze.Virtual.Json.Path.Filters;

/// <summary>
/// A literal of a comparison. <paramref name="Text"/> is set for strings and <paramref name="Number"/> for
/// numbers; <c>true</c>, <c>false</c> and <c>null</c> are described by <paramref name="Kind"/> alone.
/// </summary>
internal readonly record struct JsonPathLiteral(JsonValueKind Kind, string? Text = null, decimal Number = 0);
