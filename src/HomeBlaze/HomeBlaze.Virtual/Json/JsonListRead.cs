using System.Collections.Immutable;
using System.Text.Json;

namespace HomeBlaze.Virtual.Json;

/// <summary>The items of a list read from an answer, in answer order, with the items that were skipped. Owns the transformed document: the elements of <see cref="Items"/> are valid until it is disposed.</summary>
internal sealed class JsonListRead : IDisposable
{
    private readonly JsonDocument? _document;

    public JsonListRead(
        JsonDocument? document,
        ImmutableArray<KeyValuePair<string, JsonElement>> items,
        string? error,
        int withoutKey,
        int duplicates,
        int overLimit)
    {
        _document = document;
        Items = items;
        Error = error;
        WithoutKey = withoutKey;
        Duplicates = duplicates;
        OverLimit = overLimit;
    }

    /// <summary>The items with their keys, default when <see cref="Error"/> is set.</summary>
    public ImmutableArray<KeyValuePair<string, JsonElement>> Items { get; }

    /// <summary>Why the query found no list, or null.</summary>
    public string? Error { get; }

    /// <summary>The number of items skipped because their key is missing or not usable.</summary>
    public int WithoutKey { get; }

    /// <summary>The number of items skipped because an earlier item has the same key.</summary>
    public int Duplicates { get; }

    /// <summary>The number of items skipped because the list has more items than allowed.</summary>
    public int OverLimit { get; }

    /// <summary>Describes what was skipped, or null when nothing was.</summary>
    public string? DescribeSkipped()
    {
        if (WithoutKey == 0 && Duplicates == 0 && OverLimit == 0)
        {
            return null;
        }

        var parts = new List<string>(3);
        if (WithoutKey > 0)
        {
            parts.Add($"{Count(WithoutKey)} without a usable key");
        }

        if (Duplicates > 0)
        {
            parts.Add($"{Count(Duplicates)} with a key used before");
        }

        if (OverLimit > 0)
        {
            parts.Add($"{Count(OverLimit)} over the limit of {JsonListReader.MaximumItems}");
        }

        return string.Join(", ", parts);
    }

    public void Dispose()
    {
        _document?.Dispose();
    }

    private static string Count(int count) => count == 1 ? "1 item" : $"{count} items";
}
