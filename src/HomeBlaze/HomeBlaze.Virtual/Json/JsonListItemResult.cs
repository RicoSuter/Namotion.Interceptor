using System.Collections.Immutable;

namespace HomeBlaze.Virtual.Json;

/// <summary>What the JSON item entries of a list give for one item of an answer.</summary>
/// <param name="Key">The key of the item.</param>
/// <param name="Values">The results, indexed like the item entries of the list.</param>
internal sealed record JsonListItemResult(string Key, ImmutableArray<JsonEntryResult> Values);
