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
/// <param name="Items">The items by key, in answer order; null when <paramref name="Error"/> is set.</param>
/// <param name="Error">Why the query found no items, or null.</param>
/// <param name="Skipped">What was skipped, such as "2 items without a usable key", or null when nothing was.</param>
internal sealed record JsonDictionaryRead(OrderedDictionary<string, JsonElement>? Items, string? Error, string? Skipped)
{
    public const int MaximumItems = 500;

    // Plain digits for all 28 decimal places, as G29 writes a key below 0.0001 with an exponent.
    private const string PlainNumberFormat = "0.############################";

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
        parsedKey = null;
        if (!TryParseItemsQuery(query, out parsedQuery, out error))
        {
            return false;
        }

        return TryParseKey(key, "Key: ", out parsedKey, out error);
    }

    /// <summary>Parses the query of a dictionary, which needs a wildcard or filter.</summary>
    public static bool TryParseItemsQuery(string query, [NotNullWhen(true)] out JsonPath? parsedQuery, [NotNullWhen(false)] out string? error)
    {
        parsedQuery = null;
        if (!JsonQuery.TryParse(query, aggregate: null, out var itemsQuery, out error))
        {
            return false;
        }

        if (itemsQuery.Path.IsSingular)
        {
            error = "A dictionary needs a query that selects its items, such as $.channels[*].";
            return false;
        }

        parsedQuery = itemsQuery.Path;
        return true;
    }

    /// <summary>Parses the key of a dictionary, which selects at most one value.</summary>
    public static bool TryParseKey(string key, [NotNullWhen(true)] out JsonPath? parsedKey, [NotNullWhen(false)] out string? error) =>
        TryParseKey(key, parseErrorPrefix: string.Empty, out parsedKey, out error);

    // The prefix tells a parse error of the key from one of the query where both show as one message.
    private static bool TryParseKey(
        string key, string parseErrorPrefix, [NotNullWhen(true)] out JsonPath? parsedKey, [NotNullWhen(false)] out string? error)
    {
        parsedKey = null;
        if (!JsonQuery.TryParse(key, aggregate: null, out var keyQuery, out var keyError))
        {
            error = parseErrorPrefix + keyError;
            return false;
        }

        if (!keyQuery.Path.IsSingular)
        {
            error = "The key needs a query that selects one value, such as $.channelId.";
            return false;
        }

        error = null;
        parsedKey = keyQuery.Path;
        return true;
    }

    /// <summary>
    /// Selects the items on the document and reads the key of each. Does not throw for an answer the queries do not
    /// match: a missing array and a query that selects more than <see cref="JsonPath.MaximumSelectedValues"/> items
    /// are the <see cref="Error"/> of the result, an empty array has no items.
    /// </summary>
    public static JsonDictionaryRead Read(JsonElement document, JsonPath query, JsonPath key)
    {
        var selection = query.Select(document);
        if (selection.Error is not null)
        {
            return new JsonDictionaryRead(null, selection.Error, null);
        }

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
        var selection = key.Select(item);
        if (selection.Count != 1)
        {
            return null;
        }

        var value = selection[0];
        var text = value.ValueKind switch
        {
            JsonValueKind.String => JsonPathText.TryGetText(value, out var stringText) ? stringText : null,
            // Never through double: it would merge distinct large integers into one key.
            JsonValueKind.Number => value.TryGetDecimal(out var number) ? number.ToString(PlainNumberFormat, CultureInfo.InvariantCulture) : null,
            _ => null
        };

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
