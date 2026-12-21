using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Text.Json;
using HomeBlaze.Virtual.Json;
using HomeBlaze.Virtual.Runtime;

namespace HomeBlaze.Virtual.Lists;

/// <summary>
/// A list of an HTTP subject: a dictionary property with one child per key of the latest answer of its source.
/// </summary>
internal sealed class JsonList
{
    /// <summary>Appended to the path of a list for the paths of its item entries, such as Channels[*]/Snr.</summary>
    public const string ItemPathSuffix = "[*]";

    private readonly JsonQuery _query;
    private readonly JsonQuery _key;
    private readonly VirtualListProperty _property;
    private readonly Func<JsonListItem, VirtualNode> _createNode;

    // Serializes the reconciliations, as an ended run may still reconcile while the next one does.
    private readonly Lock _reconcileLock = new();

    // The items of the children the property holds, which Keep reads without touching the property. Replaced by Reconcile;
    // a dictionary is never changed after it is published here.
    private volatile Dictionary<string, JsonListItem> _map = new(StringComparer.Ordinal);

    // Read and written under the polling lock only.
    private ImmutableArray<string> _messages = [];

    /// <param name="path">See <see cref="Path"/>.</param>
    /// <param name="source">See <see cref="Source"/>.</param>
    /// <param name="query">The query of the list on the answer.</param>
    /// <param name="key">The query of the key on an item.</param>
    /// <param name="itemEntries">See <see cref="ItemEntries"/>.</param>
    /// <param name="property">The property that holds the children.</param>
    /// <param name="createNode">Creates the child of an item, which adds the item's entries when it attaches.</param>
    public JsonList(
        string path,
        string source,
        JsonQuery query,
        JsonQuery key,
        ImmutableArray<JsonListItemEntry> itemEntries,
        VirtualListProperty property,
        Func<JsonListItem, VirtualNode> createNode)
    {
        Path = path;
        Source = source;
        _query = query;
        _key = key;
        ItemEntries = itemEntries;
        _property = property;
        _createNode = createNode;
    }

    /// <summary>The path of the list in the tree of its subject.</summary>
    public string Path { get; }

    /// <summary>The name of the source whose answer the list queries.</summary>
    public string Source { get; }

    /// <summary>The JSON item entries that were not rejected, in their order.</summary>
    public ImmutableArray<JsonListItemEntry> ItemEntries { get; }

    /// <summary>
    /// Finds the item entry with the name; false when the list has none, such as when it was rejected.
    /// </summary>
    public bool TryGetItemEntry(string name, out int index, [NotNullWhen(true)] out JsonListItemEntry? itemEntry)
    {
        for (index = 0; index < ItemEntries.Length; index++)
        {
            if (ItemEntries[index].Name == name)
            {
                itemEntry = ItemEntries[index];
                return true;
            }
        }

        itemEntry = null;
        return false;
    }

    /// <summary>
    /// Evaluates the list and the item entries of each item on the document, without keeping the result. Can be called from
    /// any thread while the document is alive; the result does not depend on it.
    /// </summary>
    public JsonListResult Evaluate(JsonElement document)
    {
        using var read = JsonListRead.Read(document, _query, _key);
        if (read.Error is { } error)
        {
            return new JsonListResult(null, [$"{Path}: {error}"]);
        }

        var items = new OrderedDictionary<string, ImmutableArray<JsonEntryResult>>(read.Items!.Count, StringComparer.Ordinal);
        var itemErrors = new JsonListItemErrors(ItemEntries.Length);
        foreach (var (itemKey, element) in read.Items)
        {
            items.Add(itemKey, EvaluateItem(element, itemErrors));
        }

        var errorLines = itemErrors.Describe(Path, ItemEntries);
        return new JsonListResult(items, read.Skipped is { } skipped ? [$"{Path}: {skipped}", .. errorLines] : errorLines);
    }

    /// <summary>
    /// Keeps the values of the result in the entries of the children, without publishing them: the item's values for a
    /// child whose key is in the list of the result, otherwise none. Adds the entries whose value changed. Keeps the
    /// messages of the result. Only under the polling lock.
    /// </summary>
    public void Keep(JsonListResult result, ref List<JsonEntry>? changedEntries)
    {
        _messages = result.Messages;
        foreach (var (key, item) in _map)
        {
            var values = result.IsList && result.Items.TryGetValue(key, out var itemValues) ? itemValues : default;
            var entries = item.Entries;
            for (var index = 0; index < entries.Length; index++)
            {
                if (entries[index] is { } entry && entry.Keep(values.IsDefault ? JsonEntryResult.Empty : values[index]))
                {
                    (changedEntries ??= []).Add(entry);
                }
            }
        }
    }

    /// <summary>
    /// Makes the children follow the keys of the result: adds a child for a new key, with the values of the result, and
    /// removes the child of a missing key. Assigns the property only when its keys change, with the children ordered by
    /// <see cref="JsonListKeyComparer"/>, so the order never depends on the answer. Does nothing when the result
    /// has no list. Never under the polling lock, as assigning the children takes the lifecycle lock. Throws when assigning
    /// the property throws, such as by an observer of it; the values of the next result then reach the children the property
    /// holds.
    /// </summary>
    /// <remarks>
    /// A result of an ended run that is reconciled after one of the current run can add a child with the ended run's
    /// values; the next answer of the current run corrects them.
    /// </remarks>
    public void Reconcile(JsonListResult result)
    {
        if (!result.IsList)
        {
            return;
        }

        lock (_reconcileLock)
        {
            // What the property holds now, so that a late reconciliation of an ended run is corrected by the next one.
            var children = _property.Children;
            if (HasKeys(children, result.Items))
            {
                if (!IsMapOf(children))
                {
                    SetMap(children);
                }

                return;
            }

            var keys = new string[result.Items.Count];
            result.Items.Keys.CopyTo(keys, 0);
            Array.Sort(keys, JsonListKeyComparer.Instance);
            var newChildren = new OrderedDictionary<string, VirtualNode>(keys.Length, StringComparer.Ordinal);
            foreach (var itemKey in keys)
            {
                newChildren.Add(
                    itemKey, children.TryGetValue(itemKey, out var existing) ? existing : CreateNode(itemKey, result.Items[itemKey]));
            }

            try
            {
                _property.Assign(newChildren);
            }
            finally
            {
                // Also when the write failed or an observer of it threw, so that Keep reaches the children the property holds.
                SetMap(_property.Children);
            }
        }
    }

    /// <summary>The messages of the last result that was kept. Only under the polling lock.</summary>
    public ImmutableArray<string> GetMessages() => _messages;

    private ImmutableArray<JsonEntryResult> EvaluateItem(JsonElement element, JsonListItemErrors itemErrors)
    {
        var values = new JsonEntryResult[ItemEntries.Length];
        for (var index = 0; index < values.Length; index++)
        {
            var itemEntry = ItemEntries[index];
            if (itemEntry.Query.TryEvaluate(element, itemEntry.DataType, out var value, out var error))
            {
                values[index] = value is null ? JsonEntryResult.Empty : new JsonEntryResult(value, null);
            }
            else
            {
                itemErrors.Add(index, error);
                values[index] = new JsonEntryResult(null, error);
            }
        }

        return ImmutableCollectionsMarshal.AsImmutableArray(values);
    }

    private static bool HasKeys(IReadOnlyDictionary<string, VirtualNode> children, OrderedDictionary<string, ImmutableArray<JsonEntryResult>> items)
    {
        if (children.Count != items.Count)
        {
            return false;
        }

        foreach (var key in items.Keys)
        {
            if (!children.ContainsKey(key))
            {
                return false;
            }
        }

        return true;
    }

    private bool IsMapOf(IReadOnlyDictionary<string, VirtualNode> children)
    {
        var map = _map;
        if (map.Count != children.Count)
        {
            return false;
        }

        foreach (var (key, node) in children)
        {
            if (!map.TryGetValue(key, out var item) || !ReferenceEquals(item, node.Item))
            {
                return false;
            }
        }

        return true;
    }

    // An item is handed over before it enters the map, so a child that attaches later does not keep an outdated answer.
    private void SetMap(IReadOnlyDictionary<string, VirtualNode> children)
    {
        var map = new Dictionary<string, JsonListItem>(children.Count, StringComparer.Ordinal);
        foreach (var (key, node) in children)
        {
            if (node.Item is { } item)
            {
                item.HandOver();
                map.Add(key, item);
            }
        }

        _map = map;
    }

    private VirtualNode CreateNode(string key, ImmutableArray<JsonEntryResult> values) =>
        _createNode(new JsonListItem(this, key, values));
}
