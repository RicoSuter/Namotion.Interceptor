using System.Collections.Immutable;
using System.Runtime.InteropServices;

namespace HomeBlaze.Virtual.Json;

/// <summary>
/// The JSON entries of one child of a list, with the values of the answer that added the child. The materializer adds
/// the entries when the child attaches; <see cref="JsonList"/> keeps their values.
/// </summary>
internal sealed class JsonListItem
{
    private readonly ImmutableArray<JsonListItemEntry> _itemEntries;
    private readonly ImmutableArray<JsonEntryResult> _initialValues;

    // Replaced, never changed, so that a reader of the array never sees an entry before its initial value is kept.
    private volatile JsonEntry?[] _entries;
    private volatile bool _isHandedOver;

    public JsonListItem(string key, string source, ImmutableArray<JsonListItemEntry> itemEntries, ImmutableArray<JsonEntryResult> initialValues)
    {
        Key = key;
        Source = source;
        _itemEntries = itemEntries;
        _initialValues = initialValues;
        _entries = new JsonEntry?[itemEntries.Length];
    }

    /// <summary>The key of the child.</summary>
    public string Key { get; }

    /// <summary>The name of the source whose answer the list queries.</summary>
    public string Source { get; }

    /// <summary>
    /// The entries, indexed like the item entries of the list; null for one that was not added (yet) or was rejected.
    /// </summary>
    public ImmutableArray<JsonEntry?> Entries => ImmutableCollectionsMarshal.AsImmutableArray(_entries);

    /// <summary>The item entry with the name, or null when the list has none, such as when it was rejected.</summary>
    public JsonListItemEntry? Find(string name)
    {
        var index = IndexOf(name);
        return index < 0 ? null : _itemEntries[index];
    }

    /// <summary>
    /// Adds the entry of the item entry with the name and keeps its initial value: the one of the answer that added the
    /// child, or none when the child attaches after it was handed over, as that answer may be outdated by then. Called by
    /// the materializer under the lifecycle lock.
    /// </summary>
    public void Add(string name, JsonEntry entry)
    {
        var index = IndexOf(name);
        if (index < 0)
        {
            throw new InvalidOperationException($"The list has no item entry {name}.");
        }

        // Kept before the entry is in the array, as only then the polling may keep values of it too.
        entry.Keep(_isHandedOver ? JsonEntryResult.Empty : _initialValues[index]);
        var entries = (JsonEntry?[])_entries.Clone();
        entries[index] = entry;
        _entries = entries;
    }

    /// <summary>
    /// Marks the child as handed over to the polling, which keeps its values from now on. Called by <see cref="JsonList"/>
    /// before the item enters its map.
    /// </summary>
    public void HandOver() => _isHandedOver = true;

    private int IndexOf(string name)
    {
        for (var index = 0; index < _itemEntries.Length; index++)
        {
            if (_itemEntries[index].Name == name)
            {
                return index;
            }
        }

        return -1;
    }
}
