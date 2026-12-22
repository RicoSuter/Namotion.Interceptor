using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using HomeBlaze.Virtual.Json;
using HomeBlaze.Virtual.Json.Path;

namespace HomeBlaze.Virtual.Dictionaries;

/// <summary>
/// The items of a dictionary read from an answer, in answer order, with the items that were skipped. The elements of
/// <see cref="Items"/> are valid as long as the document they were read from.
/// </summary>
internal sealed class JsonDictionaryRead
{
    public const int MaximumItems = 500;

    private JsonDictionaryRead(OrderedDictionary<string, JsonElement>? items, string? error, string? skipped)
    {
        Items = items;
        Error = error;
        Skipped = skipped;
    }

    /// <summary>The items by key, in answer order; null when <see cref="Error"/> is set.</summary>
    public OrderedDictionary<string, JsonElement>? Items { get; }

    /// <summary>Why the query found no items, or null.</summary>
    public string? Error { get; }

    /// <summary>What was skipped, such as "2 items without a usable key", or null when nothing was.</summary>
    public string? Skipped { get; }

    /// <summary>
    /// Parses the query of a dictionary, which needs a wildcard or filter, and its key, which selects at most one value.
    /// The parse error of the key starts with "Key: ".
    /// </summary>
    public static bool TryParseQueries(
        string query,
        string key,
        [NotNullWhen(true)] out JsonPath? parsedQuery,
        [NotNullWhen(true)] out JsonPath? parsedKey,
        [NotNullWhen(false)] out string? error)
    {
        parsedQuery = null;
        parsedKey = null;
        if (!JsonQuery.TryParse(query, aggregate: null, out var itemsQuery, out error))
        {
            return false;
        }

        if (itemsQuery.Path.IsSingular)
        {
            error = "A dictionary needs a query that selects its items, such as $.channels[*].";
            return false;
        }

        if (!JsonQuery.TryParse(key, aggregate: null, out var keyQuery, out var keyError))
        {
            error = "Key: " + keyError;
            return false;
        }

        if (!keyQuery.Path.IsSingular)
        {
            error = "The key needs a query that selects one value, such as $.channelId.";
            return false;
        }

        parsedQuery = itemsQuery.Path;
        parsedKey = keyQuery.Path;
        return true;
    }

    /// <summary>
    /// Selects the items on the document and reads the key of each. Does not throw for an answer the queries do not
    /// match: a missing array is the <see cref="Error"/> of the result, an empty one has no items.
    /// </summary>
    public static JsonDictionaryRead Read(JsonElement document, JsonPath query, JsonPath key)
    {
        var selection = query.Select(document);
        if (selection.IsMissing)
        {
            return new JsonDictionaryRead(null, "The query finds no array.", null);
        }

        var items = new OrderedDictionary<string, JsonElement>(Math.Min(selection.Count, MaximumItems), StringComparer.Ordinal);
        int withoutKey = 0, duplicates = 0, overLimit = 0;
        for (var index = 0; index < selection.Count; index++)
        {
            if (items.Count >= MaximumItems)
            {
                overLimit = selection.Count - index;
                break;
            }

            var item = selection[index];
            var text = TryReadKey(item, key);
            if (text is null)
            {
                withoutKey++;
            }
            else if (!items.TryAdd(text, item))
            {
                duplicates++;
            }
        }

        return new JsonDictionaryRead(items, null, DescribeSkipped(withoutKey, duplicates, overLimit));
    }

    /// <summary>Such as "1 item" or "2 items".</summary>
    public static string DescribeItemCount(int count) => count == 1 ? "1 item" : $"{count} items";

    private static string? DescribeSkipped(int withoutKey, int duplicates, int overLimit)
    {
        if (withoutKey == 0 && duplicates == 0 && overLimit == 0)
        {
            return null;
        }

        var parts = new List<string>(3);
        if (withoutKey > 0)
        {
            parts.Add($"{DescribeItemCount(withoutKey)} without a usable key");
        }

        if (duplicates > 0)
        {
            parts.Add($"{DescribeItemCount(duplicates)} with a key used before");
        }

        if (overLimit > 0)
        {
            parts.Add($"{DescribeItemCount(overLimit)} over the limit of {MaximumItems}");
        }

        return string.Join(", ", parts);
    }

    private static string? TryReadKey(JsonElement item, JsonPath key)
    {
        // The key query is singular, so the selection holds at most one value and needs no list.
        var selection = key.Select(item);
        if (selection.Count != 1)
        {
            return null;
        }

        var value = selection[0];
        string? text;
        switch (value.ValueKind)
        {
            case JsonValueKind.String:
                JsonValueConverter.TryGetText(value, out text, out _);
                break;
            case JsonValueKind.Number:
                // Never through double: it would merge distinct large integers into one key.
                text = value.TryGetDecimal(out var number) ? number.ToString("G29", CultureInfo.InvariantCulture) : null;
                break;
            default:
                return null;
        }

        return text is not null && IsUsable(text) ? text : null;
    }

    private static bool IsUsable(string text)
    {
        if (text.Length == 0 || text is "." or "..")
        {
            return false;
        }

        foreach (var character in text)
        {
            if (!char.IsLetterOrDigit(character) && character is not ('_' or '-' or '.' or ':'))
            {
                return false;
            }
        }

        return true;
    }
}
