using System.Collections.Immutable;

namespace HomeBlaze.Virtual.Json;

/// <summary>What the query of a list gives for one answer.</summary>
/// <param name="Items">The items in answer order, default when the answer has no list.</param>
/// <param name="ItemsByKey">The items by key, null when the answer has no list.</param>
/// <param name="Error">Why the answer has no list, or null.</param>
/// <param name="Skipped">Which items were skipped, or null.</param>
/// <param name="ItemErrors">One line per item entry that has an error in any item, in item entry order.</param>
internal sealed record JsonListResult(
    ImmutableArray<JsonListItemResult> Items,
    IReadOnlyDictionary<string, JsonListItemResult>? ItemsByKey,
    string? Error,
    string? Skipped,
    ImmutableArray<string> ItemErrors)
{
    /// <summary>The result without an answer: no list, no error and nothing skipped.</summary>
    public static readonly JsonListResult Empty = new(default, null, null, null, []);

    /// <summary>Whether the answer has a list, which then sets the keys of the children.</summary>
    public bool IsList => !Items.IsDefault;
}
