using System.Collections.Immutable;

namespace HomeBlaze.Virtual.Lists;

/// <summary>
/// The errors of the item entries of a list over the items of one answer: the first error of each item entry in answer
/// order and the number of items with one.
/// </summary>
internal sealed class JsonListItemErrors(int itemEntryCount)
{
    private (string? First, int Count)[]? _errors;

    /// <summary>Adds the error of the item entry at the index for one item.</summary>
    public void Add(int index, string error)
    {
        _errors ??= new (string? First, int Count)[itemEntryCount];
        ref var itemEntryErrors = ref _errors[index];
        itemEntryErrors.First ??= error;
        itemEntryErrors.Count++;
    }

    /// <summary>
    /// One line per item entry with an error, in item entry order, such as Channels[*]/Snr: error (2 items).
    /// </summary>
    public ImmutableArray<string> Describe(string path, ImmutableArray<JsonListItemEntry> itemEntries)
    {
        if (_errors is null)
        {
            return [];
        }

        var lines = ImmutableArray.CreateBuilder<string>();
        for (var index = 0; index < itemEntries.Length; index++)
        {
            if (_errors[index] is { First: { } error, Count: var errorCount })
            {
                var count = errorCount == 1 ? "1 item" : $"{errorCount} items";
                lines.Add($"{path}{JsonList.ItemPathSuffix}/{itemEntries[index].Name}: {error} ({count})");
            }
        }

        return lines.ToImmutable();
    }
}
