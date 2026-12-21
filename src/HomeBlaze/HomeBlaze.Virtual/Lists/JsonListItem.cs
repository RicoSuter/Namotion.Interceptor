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
    private readonly string _listPath;
    private readonly ImmutableArray<JsonEntryResult> _initialValues;

    // Replaced, never changed, so that a reader of the array never sees an entry before its initial value is kept.
    private volatile JsonEntry?[] _entries;
    private volatile bool _isHandedOver;

    /// <param name="listPath">The path of the list in the tree of its subject.</param>
    /// <param name="key">The key of the child.</param>
    /// <param name="source">The name of the source whose answer the list queries.</param>
    /// <param name="itemEntries">The JSON item entries of the list.</param>
    /// <param name="initialValues">The values of the answer that added the child, indexed like the item entries.</param>
    public JsonListItem(
        string listPath, string key, string source, ImmutableArray<JsonListItemEntry> itemEntries, ImmutableArray<JsonEntryResult> initialValues)
    {
        _listPath = listPath;
        Key = key;
        Source = source;
        ItemEntries = itemEntries;
        _initialValues = initialValues;
        _entries = new JsonEntry?[itemEntries.Length];
    }

    /// <summary>The key of the child.</summary>
    public string Key { get; }

    /// <summary>The name of the source whose answer the list queries.</summary>
    public string Source { get; }

    /// <summary>The JSON item entries of the list, which were not rejected, in their order.</summary>
    public ImmutableArray<JsonListItemEntry> ItemEntries { get; }

    /// <summary>
    /// The entries, indexed like the item entries of the list; null for one that was not added (yet) or was rejected.
    /// </summary>
    public ImmutableArray<JsonEntry?> Entries => ImmutableCollectionsMarshal.AsImmutableArray(_entries);

    /// <summary>
    /// The index of the item entry with the name, or -1 when the list has none, such as when it was rejected.
    /// </summary>
    public int IndexOf(string name)
    {
        for (var index = 0; index < ItemEntries.Length; index++)
        {
            if (ItemEntries[index].Name == name)
            {
                return index;
            }
        }

        return -1;
    }

    /// <summary>The path of the entry of the item entry with the name in this child, such as Channels[1]/Snr.</summary>
    public string GetEntryPath(string name) => $"{_listPath}[{Key}]{SubjectPathResolver.Separator}{name}";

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
