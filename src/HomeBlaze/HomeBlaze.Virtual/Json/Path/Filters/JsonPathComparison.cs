using System.Collections.Immutable;

namespace HomeBlaze.Virtual.Json.Path.Filters;

/// <summary>
/// Compares the value at the path (left side) with a literal (right side). A query with the literal first is
/// stored with the mirrored operator.
/// </summary>
internal sealed record JsonPathComparison(
    ImmutableArray<JsonPathSegment> Path,
    JsonPathComparisonOperator Operator,
    JsonPathLiteral Literal) : JsonPathFilterTerm(Path);
