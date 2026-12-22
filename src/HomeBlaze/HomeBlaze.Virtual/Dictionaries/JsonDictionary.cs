using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using HomeBlaze.Services;
using HomeBlaze.Virtual.Json;
using HomeBlaze.Virtual.Json.Path;
using HomeBlaze.Virtual.Runtime;

namespace HomeBlaze.Virtual.Dictionaries;

/// <summary>
/// A dictionary of an HTTP subject: a dictionary property with one child per key of the latest answer of its source.
/// </summary>
internal sealed class JsonDictionary
{
    /// <summary>Appended to the path of a dictionary for the paths of its item entries, such as Channels[*]/Snr.</summary>
    public const string ItemPathSuffix = "[*]";

    private readonly JsonPath _query;
    private readonly JsonPath _key;
    private readonly VirtualDictionaryProperty _property;
    private readonly Func<JsonDictionaryItem, VirtualNode> _createNode;

    // Serializes the reconciliations, as an ended run may still reconcile while the next one does.
    private readonly Lock _reconcileLock = new();

    // The items of the children the property holds, which Keep reads without touching the property. Replaced by Reconcile;
    // a dictionary is never changed after it is published here.
    private volatile Dictionary<string, JsonDictionaryItem> _map = new(StringComparer.Ordinal);

    // Read and written under the polling lock only.
    private ImmutableArray<string> _messages = [];

    /// <param name="path">See <see cref="Path"/>.</param>
    /// <param name="source">See <see cref="Source"/>.</param>
    /// <param name="query">The query of the items on the answer.</param>
    /// <param name="key">The query of the key on an item, which selects at most one value.</param>
    /// <param name="itemEntries">See <see cref="ItemEntries"/>.</param>
    /// <param name="property">The property that holds the children.</param>
    /// <param name="createNode">Creates the child of an item, which adds the item's entries when it attaches.</param>
    public JsonDictionary(
        string path,
        string source,
        JsonPath query,
        JsonPath key,
        ImmutableArray<JsonDictionaryItemEntry> itemEntries,
        VirtualDictionaryProperty property,
        Func<JsonDictionaryItem, VirtualNode> createNode)
    {
        Path = path;
        Source = source;
        _query = query;
        _key = key;
        ItemEntries = itemEntries;
        _property = property;
        _createNode = createNode;
    }

    /// <summary>The path of the dictionary in the tree of its subject.</summary>
    public string Path { get; }

    /// <summary>The name of the source whose answer the dictionary queries.</summary>
    public string Source { get; }

    /// <summary>The JSON item entries that were not rejected, in their order.</summary>
    public ImmutableArray<JsonDictionaryItemEntry> ItemEntries { get; }

    /// <summary>
    /// Finds the item entry with the name; false when the dictionary has none, such as when it was rejected.
    /// </summary>
    public bool TryGetItemEntry(string name, out int index, [NotNullWhen(true)] out JsonDictionaryItemEntry? itemEntry)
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
    /// Evaluates the dictionary and the item entries of each item on the document, without keeping the result. Can be
    /// called from any thread while the document is alive; the result does not depend on it.
    /// </summary>
    public JsonDictionaryResult Evaluate(JsonElement document)
    {
        var read = JsonDictionaryRead.Read(document, _query, _key);
        if (read.Error is { } error)
        {
            return new JsonDictionaryResult(null, [$"{Path}: {error}"]);
        }

        var items = new OrderedDictionary<string, ImmutableArray<JsonEntryResult>>(read.Items!.Count, StringComparer.Ordinal);
        // Per item entry, the first error in answer order and the number of items with one; allocated on the first error.
        (string? First, int Count)[]? itemErrors = null;
        foreach (var (itemKey, element) in read.Items)
        {
            items.Add(itemKey, EvaluateItem(element, ref itemErrors));
        }

        ImmutableArray<string> messages = read.Skipped is { } skipped ? [$"{Path}: {skipped}"] : [];
        if (itemErrors is not null)
        {
            // One line per item entry with an error, in item entry order, such as Channels[*]/Snr: error (2 items).
            var lines = messages.ToBuilder();
            for (var index = 0; index < itemErrors.Length; index++)
            {
                if (itemErrors[index] is { First: { } itemError, Count: var errorCount })
                {
                    lines.Add(
                        $"{Path}{ItemPathSuffix}{SubjectPathResolver.Separator}{ItemEntries[index].Name}: {itemError} ({JsonDictionaryRead.DescribeItemCount(errorCount)})");
                }
            }

            messages = lines.ToImmutable();
        }

        return new JsonDictionaryResult(items, messages);
    }

    /// <summary>
    /// Keeps the values of the result in the entries of the children, without publishing them: the item's values for a
    /// child whose key is in the items of the result, otherwise none. Adds the entries whose value changed. Keeps the
    /// messages of the result. Only under the polling lock.
    /// </summary>
    public void Keep(JsonDictionaryResult result, ref List<JsonEntry>? changedEntries)
    {
        _messages = result.Messages;
        foreach (var (key, item) in _map)
        {
            var values = result.HasItems && result.Items.TryGetValue(key, out var itemValues) ? itemValues : default;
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
    /// key: numbers first by their value, then the other keys ordinally. Does nothing when the result has no items. Never
    /// under the polling lock, as assigning the children takes the lifecycle lock. Throws when assigning the property
    /// throws, such as by an observer of it.
    /// </summary>
    /// <remarks>
    /// A result of an ended run that is reconciled after one of the current run can add a child with the ended run's
    /// values; the next answer of the current run corrects them.
    /// </remarks>
    public void Reconcile(JsonDictionaryResult result)
    {
        if (!result.HasItems)
        {
            return;
        }

        lock (_reconcileLock)
        {
            // What the property holds now, so that a late reconciliation of an ended run is corrected by the next one.
            var children = _property.Children;
            if (HasKeys(children, result.Items))
            {
                return;
            }

            var keys = new string[result.Items.Count];
            result.Items.Keys.CopyTo(keys, 0);
            Array.Sort(keys, CompareKeys);
            var newChildren = new OrderedDictionary<string, VirtualNode>(keys.Length, StringComparer.Ordinal);
            foreach (var itemKey in keys)
            {
                newChildren.Add(
                    itemKey,
                    children.TryGetValue(itemKey, out var existing)
                        ? existing
                        : _createNode(new JsonDictionaryItem(this, itemKey, result.Items[itemKey])));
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

    private ImmutableArray<JsonEntryResult> EvaluateItem(JsonElement element, ref (string? First, int Count)[]? itemErrors)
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
                itemErrors ??= new (string? First, int Count)[ItemEntries.Length];
                ref var itemEntryErrors = ref itemErrors[index];
                itemEntryErrors.First ??= error;
                itemEntryErrors.Count++;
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

    // An item is handed over before it enters the map, so a child that attaches later does not keep an outdated answer.
    private void SetMap(IReadOnlyDictionary<string, VirtualNode> children)
    {
        var map = new Dictionary<string, JsonDictionaryItem>(children.Count, StringComparer.Ordinal);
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

    // Keys that are numbers first, by their value, then the other keys ordinally. Two numbers of the same value, such as
    // 01 and 1, are ordered ordinally.
    private static int CompareKeys(string x, string y)
    {
        var xIsNumber = decimal.TryParse(x, NumberStyles.Float, CultureInfo.InvariantCulture, out var xNumber);
        var yIsNumber = decimal.TryParse(y, NumberStyles.Float, CultureInfo.InvariantCulture, out var yNumber);
        if (xIsNumber != yIsNumber)
        {
            return xIsNumber ? -1 : 1;
        }

        if (xIsNumber && xNumber.CompareTo(yNumber) is var byValue and not 0)
        {
            return byValue;
        }

        return string.CompareOrdinal(x, y);
    }
}
