using System.Collections.Immutable;
using HomeBlaze.Virtual.Json.Path.Filters;

namespace HomeBlaze.Virtual.Json.Path;

/// <summary>Selects the items of an array or member values of an object that match all terms.</summary>
internal sealed record JsonPathFilterSegment(ImmutableArray<JsonPathFilterTerm> Terms) : JsonPathSegment;
