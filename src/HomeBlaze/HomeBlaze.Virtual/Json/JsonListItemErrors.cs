using System.Collections.Immutable;

namespace HomeBlaze.Virtual.Json;

/// <summary>
/// The errors of the item entries of a list over the items of one answer: the first error of each item entry in answer
/// order and the number of items with one.
/// </summary>
internal sealed class JsonListItemErrors(int itemEntryCount)
{
    private string?[]? _firstErrors;
    private int[]? _counts;

    /// <summary>Adds the error of the item entry at the index for one item.</summary>
    public void Add(int index, string error)
    {
        _firstErrors ??= new string?[itemEntryCount];
        _counts ??= new int[itemEntryCount];
        _firstErrors[index] ??= error;
        _counts[index]++;
    }

    /// <summary>One line per item entry with an error, in item entry order, such as Channels[*]/Snr: error (2 items).</summary>
    public ImmutableArray<string> Describe(string path, ImmutableArray<JsonListItemEntry> itemEntries)
    {
        if (_firstErrors is null || _counts is null)
        {
            return [];
        }

        var lines = ImmutableArray.CreateBuilder<string>();
        for (var index = 0; index < itemEntries.Length; index++)
        {
            if (_firstErrors[index] is { } error)
            {
                var count = _counts[index] == 1 ? "1 item" : $"{_counts[index]} items";
                lines.Add($"{path}{JsonList.ItemPathSuffix}/{itemEntries[index].Name}: {error} ({count})");
            }
        }

        return lines.ToImmutable();
    }
}
