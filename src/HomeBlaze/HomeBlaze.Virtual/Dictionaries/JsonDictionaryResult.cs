using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using HomeBlaze.Virtual.Json;

namespace HomeBlaze.Virtual.Dictionaries;

/// <summary>What the query of a dictionary gives for one answer.</summary>
/// <param name="Items">
/// The results of the item entries by key, in answer order, each indexed like the item entries of the dictionary; null
/// when the answer has no array to select the items from. Never changed.
/// </param>
/// <param name="Messages">
/// Why the answer has no items, which items were skipped and the errors of the item entries, each with the path of the
/// dictionary.
/// </param>
internal sealed record JsonDictionaryResult(OrderedDictionary<string, ImmutableArray<JsonEntryResult>>? Items, ImmutableArray<string> Messages)
{
    /// <summary>The result without an answer: no items and no messages.</summary>
    public static readonly JsonDictionaryResult Empty = new(null, []);

    /// <summary>Whether the answer has items, which then set the keys of the children; also when there are none.</summary>
    [MemberNotNullWhen(true, nameof(Items))]
    public bool HasItems => Items is not null;
}
