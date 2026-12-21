using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using HomeBlaze.Virtual.Json;

namespace HomeBlaze.Virtual.Lists;

/// <summary>What the query of a list gives for one answer.</summary>
/// <param name="Items">
/// The results of the item entries by key, in answer order, each indexed like the item entries of the list; null when the
/// answer has no list. Never changed.
/// </param>
/// <param name="Messages">
/// Why the answer has no list, which items were skipped and the errors of the item entries, each with the path of the list.
/// </param>
internal sealed record JsonListResult(OrderedDictionary<string, ImmutableArray<JsonEntryResult>>? Items, ImmutableArray<string> Messages)
{
    /// <summary>The result without an answer: no list and no messages.</summary>
    public static readonly JsonListResult Empty = new(null, []);

    /// <summary>Whether the answer has a list, which then sets the keys of the children.</summary>
    [MemberNotNullWhen(true, nameof(Items))]
    public bool IsList => Items is not null;
}
