using System.Collections.Immutable;
using System.Runtime.InteropServices;
using HomeBlaze.Services;
using HomeBlaze.Virtual.Json;

namespace HomeBlaze.Virtual.Lists;

/// <summary>
/// The JSON entries of one child of a list, with the values of the answer that added the child. The materializer adds
/// the entries when the child attaches; <see cref="JsonList"/> keeps their values.
/// </summary>
internal sealed class JsonListItem
{
    private readonly ImmutableArray<JsonEntryResult> _initialValues;

    // Replaced, never changed, so that a reader of the array never sees an entry before its initial value is kept.
    private volatile JsonEntry?[] _entries;
    private volatile bool _isHandedOver;

    /// <param name="list">See <see cref="List"/>.</param>
    /// <param name="key">See <see cref="Key"/>.</param>
    /// <param name="initialValues">The values of the answer that added the child, indexed like the item entries of the list.</param>
    public JsonListItem(JsonList list, string key, ImmutableArray<JsonEntryResult> initialValues)
    {
        List = list;
        Key = key;
        _initialValues = initialValues;
        _entries = new JsonEntry?[list.ItemEntries.Length];
    }

    /// <summary>The list that holds the child.</summary>
    public JsonList List { get; }

    /// <summary>The key of the child.</summary>
    public string Key { get; }

    /// <summary>
    /// The entries, indexed like the item entries of the list; null for one that was not added (yet) or was rejected.
    /// </summary>
    public ImmutableArray<JsonEntry?> Entries => ImmutableCollectionsMarshal.AsImmutableArray(_entries);

    /// <summary>
    /// The index of the item entry with the name, or -1 when the list has none, such as when it was rejected.
    /// </summary>
    public int IndexOf(string name)
    {
        var itemEntries = List.ItemEntries;
        for (var index = 0; index < itemEntries.Length; index++)
        {
            if (itemEntries[index].Name == name)
            {
                return index;
            }
        }

        return -1;
    }

    /// <summary>The path of the entry of the item entry with the name in this child, such as Channels[1]/Snr.</summary>
    public string GetEntryPath(string name) => $"{List.Path}[{Key}]{SubjectPathResolver.Separator}{name}";

    /// <summary>
    /// Adds the entry of the item entry at the index and keeps its initial value: the one of the answer that added the
    /// child, or none when the child attaches after it was handed over, as that answer may be outdated by then. Called by
    /// the materializer under the lifecycle lock.
    /// </summary>
    public void Add(int index, JsonEntry entry)
    {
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
}
