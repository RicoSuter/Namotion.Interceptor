using System.Collections.Immutable;
using System.Text.Json;

namespace HomeBlaze.Virtual.Json.Path.Filters;

/// <summary>
/// Compares the value at the path (left side) with a literal (right side). A query with the literal first is
/// stored with the mirrored operator. A number that does not fit <see cref="decimal"/> fulfills no comparison
/// with a number.
/// </summary>
internal sealed record JsonPathComparison(
    ImmutableArray<JsonPathSegment> Path,
    JsonPathComparisonOperator Operator,
    JsonPathLiteral Literal) : JsonPathFilterTerm(Path)
{
    public override bool Matches(JsonElement item)
    {
        // A missing value or one of another type is only unequal: it is never equal and has no order.
        if (!TryGetValue(item, out var value) || value.ValueKind != Literal.Kind)
        {
            return Operator == JsonPathComparisonOperator.NotEqual;
        }

        return Literal.Kind switch
        {
            JsonValueKind.Number => value.TryGetDecimal(out var number) && IsFulfilledBy(number.CompareTo(Literal.Number)),
            JsonValueKind.String => MatchesText(value),
            // true, false and null are equal by their kind and have no order.
            _ => Operator == JsonPathComparisonOperator.Equal
        };
    }

    private bool MatchesText(JsonElement value) => Operator switch
    {
        // ValueEquals does not allocate the string.
        JsonPathComparisonOperator.Equal => value.ValueEquals(Literal.Text),
        JsonPathComparisonOperator.NotEqual => !value.ValueEquals(Literal.Text),
        _ => IsFulfilledBy(string.CompareOrdinal(value.GetString(), Literal.Text))
    };

    private bool IsFulfilledBy(int comparison) => Operator switch
    {
        JsonPathComparisonOperator.Equal => comparison == 0,
        JsonPathComparisonOperator.NotEqual => comparison != 0,
        JsonPathComparisonOperator.LessThan => comparison < 0,
        JsonPathComparisonOperator.LessThanOrEqual => comparison <= 0,
        JsonPathComparisonOperator.GreaterThan => comparison > 0,
        JsonPathComparisonOperator.GreaterThanOrEqual => comparison >= 0,
        _ => throw new InvalidOperationException($"Unknown operator {Operator}.")
    };
}
