using System.Collections.Immutable;
using System.Text.Json;

namespace HomeBlaze.Virtual.Json.Path.Filters;

/// <summary>
/// Compares the value at the path (left side) with a literal (right side). A query with the literal first is
/// stored with the mirrored operator. As in RFC 9535, <c>!=</c> is the negation of <c>==</c>, and <c>&lt;=</c> and
/// <c>&gt;=</c> also hold for equal values. A number that does not fit <see cref="decimal"/> and a text with an
/// unpaired surrogate are not equal to and not ordered against any literal.
/// </summary>
internal sealed record JsonPathComparison(
    ImmutableArray<JsonPathSegment> Path,
    JsonPathComparisonOperator Operator,
    JsonPathLiteral Literal) : JsonPathFilterTerm(Path)
{
    public override bool Matches(JsonElement item)
    {
        // A missing value is left as Undefined, which is the kind of no literal, so it is not equal and has no order.
        TryGetValue(item, out var value);
        var isEqual = IsEqual(value);
        var order = GetOrder(value);

        return Operator switch
        {
            JsonPathComparisonOperator.Equal => isEqual,
            JsonPathComparisonOperator.NotEqual => !isEqual,
            JsonPathComparisonOperator.LessThan => order < 0,
            JsonPathComparisonOperator.LessThanOrEqual => isEqual || order < 0,
            JsonPathComparisonOperator.GreaterThan => order > 0,
            JsonPathComparisonOperator.GreaterThanOrEqual => isEqual || order > 0,
            _ => throw new InvalidOperationException($"Unknown operator {Operator}.")
        };
    }

    private bool IsEqual(JsonElement value) => value.ValueKind == Literal.Kind && Literal.Kind switch
    {
        JsonValueKind.Number => value.TryGetDecimal(out var number) && number == Literal.Number,
        JsonValueKind.String => IsSameText(value, Literal.Text),
        // true, false and null are equal by their kind.
        _ => true
    };

    // Only numbers and texts have an order. The text of a value is not read for == and !=, which would allocate it.
    private int? GetOrder(JsonElement value)
    {
        if (value.ValueKind != Literal.Kind || Operator is JsonPathComparisonOperator.Equal or JsonPathComparisonOperator.NotEqual)
        {
            return null;
        }

        return Literal.Kind switch
        {
            JsonValueKind.Number when value.TryGetDecimal(out var number) => number.CompareTo(Literal.Number),
            JsonValueKind.String when TryGetText(value, out var text) => string.CompareOrdinal(text, Literal.Text),
            _ => null
        };
    }
}
