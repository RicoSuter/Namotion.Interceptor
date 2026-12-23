using System.Collections.Immutable;
using System.Runtime.InteropServices;
using HomeBlaze.Services;
using HomeBlaze.Virtual.Json;

namespace HomeBlaze.Virtual.Dictionaries;

/// <summary>
/// The JSON entries of one child of a dictionary, with the values of the answer that added the child. The materializer
/// adds the entries when the child attaches; <see cref="JsonDictionary"/> keeps their values.
/// </summary>
internal sealed class JsonDictionaryItem
{
    private readonly ImmutableArray<JsonEntryResult> _initialValues;

    // Replaced, never changed, so that a reader of the array never sees an entry before its initial value is kept.
    private volatile JsonEntry?[] _entries;
    private volatile bool _isHandedOver;

    /// <param name="dictionary">See <see cref="Dictionary"/>.</param>
    /// <param name="key">See <see cref="Key"/>.</param>
    /// <param name="initialValues">The values of the answer that added the child, indexed like the item entries of the dictionary.</param>
    public JsonDictionaryItem(JsonDictionary dictionary, string key, ImmutableArray<JsonEntryResult> initialValues)
    {
        Dictionary = dictionary;
        Key = key;
        _initialValues = initialValues;
        _entries = new JsonEntry?[dictionary.ItemEntries.Length];
    }

    /// <summary>The dictionary that holds the child.</summary>
    public JsonDictionary Dictionary { get; }

    /// <summary>The key of the child.</summary>
    public string Key { get; }

    /// <summary>
    /// The entries, indexed like the item entries of the dictionary; null for one that was not added (yet) or was rejected.
    /// </summary>
    public ImmutableArray<JsonEntry?> Entries => ImmutableCollectionsMarshal.AsImmutableArray(_entries);

    /// <summary>The path of the entry of the item entry with the name in this child, such as Channels[1]/Snr.</summary>
    public string GetEntryPath(string name) => $"{Dictionary.Path}[{Key}]{SubjectPathResolver.Separator}{name}";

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
    /// Marks the child as handed over to the polling, which keeps its values from now on. Called by
    /// <see cref="JsonDictionary"/> before the item enters its map.
    /// </summary>
    public void HandOver() => _isHandedOver = true;
}
