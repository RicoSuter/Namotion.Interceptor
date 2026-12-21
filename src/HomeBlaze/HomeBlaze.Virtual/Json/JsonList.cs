using System.Collections.Immutable;
using System.Text.Json;
using HomeBlaze.Virtual.Http;
using HomeBlaze.Virtual.Runtime;

namespace HomeBlaze.Virtual.Json;

/// <summary>
/// A list of an HTTP subject: a dictionary property with one child per key of the latest answer of its source.
/// <see cref="HttpPolling"/> calls <see cref="Keep"/> and <see cref="GetMessages"/> under its lock and
/// <see cref="Reconcile"/> after it, never under it, as assigning the children takes the lifecycle lock.
/// </summary>
internal sealed class JsonList
{
    /// <summary>Appended to the path of a list for the paths of its item entries, such as Channels[*]/Snr.</summary>
    public const string ItemPathSuffix = "[*]";

    private readonly JsonQuery _query;
    private readonly JsonQuery _key;
    private readonly ImmutableArray<JsonListItemEntry> _itemEntries;
    private readonly VirtualListProperty _property;
    private readonly Func<JsonListItem, VirtualNode> _createNode;

    // Serializes the reconciliations, as an ended run may still reconcile while the next one does.
    private readonly Lock _reconcileLock = new();

    // The items of the children the property holds, which Keep reads without touching the property. Written by Reconcile.
    private volatile ImmutableDictionary<string, JsonListItem> _map = ImmutableDictionary.Create<string, JsonListItem>(StringComparer.Ordinal);

    // Read and written under the polling lock only.
    private JsonListResult _kept = JsonListResult.Empty;

    /// <param name="path">The path of the list in the tree of its subject.</param>
    /// <param name="source">The name of the source whose answer the list queries.</param>
    /// <param name="query">The query of the list on the answer.</param>
    /// <param name="key">The query of the key on an item.</param>
    /// <param name="itemEntries">The JSON item entries that were not rejected, in their order.</param>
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
        _itemEntries = itemEntries;
        _property = property;
        _createNode = createNode;
    }

    /// <summary>The path of the list in the tree of its subject.</summary>
    public string Path { get; }

    /// <summary>The name of the source whose answer the list queries.</summary>
    public string Source { get; }

    /// <summary>
    /// Evaluates the list and the item entries of each item on the document, without keeping the result. Can be called from
    /// any thread while the document is alive; the result does not depend on it.
    /// </summary>
    public JsonListResult Evaluate(JsonElement document)
    {
        using var read = JsonListReader.Read(document, _query, _key);
        if (read.Error is { } error)
        {
            return new JsonListResult(default, null, error, null, []);
        }

        var items = ImmutableArray.CreateBuilder<JsonListItemResult>(read.Items.Length);
        var itemsByKey = new Dictionary<string, JsonListItemResult>(read.Items.Length, StringComparer.Ordinal);
        var itemErrors = new ItemErrors(_itemEntries.Length);
        foreach (var (itemKey, element) in read.Items)
        {
            var item = new JsonListItemResult(itemKey, EvaluateItem(element, itemErrors));
            items.Add(item);
            itemsByKey.Add(itemKey, item);
        }

        return new JsonListResult(items.MoveToImmutable(), itemsByKey, null, read.DescribeSkipped(), itemErrors.Describe(Path, _itemEntries));
    }

    /// <summary>
    /// Keeps the values of the result in the entries of the children, without publishing them: the item's values for a
    /// child whose key is in the list of the result, otherwise none. Adds the entries whose value changed. Keeps the
    /// messages of the result. Only under the polling lock.
    /// </summary>
    public void Keep(JsonListResult result, ref List<JsonEntry>? changedEntries)
    {
        _kept = result;
        foreach (var (key, item) in _map)
        {
            var values = result.IsList && result.ItemsByKey!.TryGetValue(key, out var itemResult) ? itemResult.Values : default;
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
    /// removes the child of a missing key. Assigns the property only when its keys change. Does nothing when the result
    /// has no list. Never under the polling lock.
    /// </summary>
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

            var newChildren = new Dictionary<string, VirtualNode>(result.Items.Length, StringComparer.Ordinal);
            foreach (var item in result.Items)
            {
                newChildren.Add(item.Key, children.TryGetValue(item.Key, out var existing) ? existing : CreateNode(item));
            }

            _property.Assign(newChildren);
            SetMap(newChildren);
        }
    }

    /// <summary>The errors and skipped items of the last result that was kept, then those of the item entries. Only under the polling lock.</summary>
    public IEnumerable<string> GetMessages() => DescribeMessages(_kept);

    // Takes the result as an argument, as an iterator reads fields only when it is enumerated, maybe after the lock.
    private IEnumerable<string> DescribeMessages(JsonListResult kept)
    {
        if (kept.Error is { } error)
        {
            yield return $"{Path}: {error}";
        }

        if (kept.Skipped is { } skipped)
        {
            yield return $"{Path}: {skipped}";
        }

        foreach (var itemError in kept.ItemErrors)
        {
            yield return itemError;
        }
    }

    private ImmutableArray<JsonEntryResult> EvaluateItem(JsonElement element, ItemErrors itemErrors)
    {
        var values = ImmutableArray.CreateBuilder<JsonEntryResult>(_itemEntries.Length);
        for (var index = 0; index < _itemEntries.Length; index++)
        {
            var itemEntry = _itemEntries[index];
            if (itemEntry.Query.TryEvaluate(element, itemEntry.DataType, out var value, out var error))
            {
                values.Add(value is null ? JsonEntryResult.Empty : new JsonEntryResult(value, null));
            }
            else
            {
                itemErrors.Add(index, error);
                values.Add(new JsonEntryResult(null, error));
            }
        }

        return values.MoveToImmutable();
    }

    private static bool HasKeys(IReadOnlyDictionary<string, VirtualNode> children, ImmutableArray<JsonListItemResult> items)
    {
        // The keys of a result are distinct.
        if (children.Count != items.Length)
        {
            return false;
        }

        foreach (var item in items)
        {
            if (!children.ContainsKey(item.Key))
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
        var builder = ImmutableDictionary.CreateBuilder<string, JsonListItem>(StringComparer.Ordinal);
        foreach (var (key, node) in children)
        {
            if (node.Item is { } item)
            {
                item.HandOver();
                builder.Add(key, item);
            }
        }

        _map = builder.ToImmutable();
    }

    private VirtualNode CreateNode(JsonListItemResult item) => _createNode(new JsonListItem(item.Key, Source, _itemEntries, item.Values));

    // The first error of each item entry in answer order and the number of items with one.
    private sealed class ItemErrors(int itemEntryCount)
    {
        private string?[]? _firstErrors;
        private int[]? _counts;

        public void Add(int index, string error)
        {
            _firstErrors ??= new string?[itemEntryCount];
            _counts ??= new int[itemEntryCount];
            _firstErrors[index] ??= error;
            _counts[index]++;
        }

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
                    lines.Add($"{path}{ItemPathSuffix}/{itemEntries[index].Name}: {error} ({count})");
                }
            }

            return lines.ToImmutable();
        }
    }
}
