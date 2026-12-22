using System.Collections.Immutable;

namespace HomeBlaze.Virtual.Json.Path.Filters;

/// <summary>
/// A condition of a filter on the value at <paramref name="Path"/>, which starts at the filtered item (<c>@</c>)
/// and contains only name and index segments.
/// </summary>
internal abstract record JsonPathFilterTerm(ImmutableArray<JsonPathSegment> Path);
