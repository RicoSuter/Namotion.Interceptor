using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using HomeBlaze.Virtual.Json;

namespace HomeBlaze.Virtual.Lists;

/// <summary>
/// The items of a list read from an answer, in answer order, with the items that were skipped. Owns the transformed
/// document: the elements of <see cref="Items"/> are valid until it is disposed.
/// </summary>
internal sealed class JsonListRead : IDisposable
{
    public const int MaximumItems = 500;

    private readonly JsonDocument? _document;

    private JsonListRead(JsonDocument? document, OrderedDictionary<string, JsonElement>? items, string? error, string? skipped)
    {
        _document = document;
        Items = items;
        Error = error;
        Skipped = skipped;
    }

    /// <summary>The items by key, in answer order; null when <see cref="Error"/> is set.</summary>
    public OrderedDictionary<string, JsonElement>? Items { get; }

    /// <summary>Why the query found no list, or null.</summary>
    public string? Error { get; }

    /// <summary>What was skipped, such as "2 items without a usable key", or null when nothing was.</summary>
    public string? Skipped { get; }

    /// <summary>Parses the query of a list and its key. The error of the key starts with "Key: ".</summary>
    public static bool TryParseQueries(
        string query,
        string key,
        [NotNullWhen(true)] out JsonQuery? parsedQuery,
        [NotNullWhen(true)] out JsonQuery? parsedKey,
        [NotNullWhen(false)] out string? error)
    {
        parsedKey = null;
        if (!JsonQuery.TryParse(query, out parsedQuery, out error))
        {
            return false;
        }

        if (!JsonQuery.TryParse(key, out parsedKey, out var keyError))
        {
            error = "Key: " + keyError;
            return false;
        }

        return true;
    }

    /// <summary>
    /// Evaluates the list query on the document and the key query on each item. Does not throw for an answer the queries
    /// do not match: that is the <see cref="Error"/> of the result. The caller disposes the result; its items stay valid
    /// after the source document is disposed.
    /// </summary>
    public static JsonListRead Read(JsonElement document, JsonQuery query, JsonQuery key)
    {
        if (!query.TryTransform(document, out var result))
        {
            return new JsonListRead(null, null, "The query could not be applied to the answer.", null);
        }

        var root = result.RootElement;
        switch (root.ValueKind)
        {
            case JsonValueKind.Array:
                break;
            case JsonValueKind.Null:
            case JsonValueKind.Undefined:
                return new JsonListRead(result, null, "The query finds no list.", null);
            case JsonValueKind.Object:
                return new JsonListRead(result, null, "The result is an object, not a list. Append \".*\" to the query to take its values.", null);
            default:
                return new JsonListRead(result, null, "The result is not a list.", null);
        }

        try
        {
            var items = new OrderedDictionary<string, JsonElement>(StringComparer.Ordinal);
            int withoutKey = 0, duplicates = 0, overLimit = 0;

            foreach (var item in root.EnumerateArray())
            {
                if (items.Count >= MaximumItems)
                {
                    overLimit++;
                    continue;
                }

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

            return new JsonListRead(result, items, null, DescribeSkipped(withoutKey, duplicates, overLimit));
        }
        catch
        {
            result.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        _document?.Dispose();
    }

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

    /// <summary>Such as "1 item" or "2 items".</summary>
    public static string DescribeItemCount(int count) => count == 1 ? "1 item" : $"{count} items";

    private static string? TryReadKey(JsonElement item, JsonQuery key)
    {
        if (!key.TryTransform(item, out var result))
        {
            return null;
        }

        using (result)
        {
            var root = result.RootElement;
            string? text;
            switch (root.ValueKind)
            {
                case JsonValueKind.String:
                    text = root.GetString();
                    break;
                case JsonValueKind.Number:
                    // Never through double: it would merge distinct large integers into one key.
                    text = root.TryGetDecimal(out var number) ? number.ToString("G29", CultureInfo.InvariantCulture) : null;
                    break;
                default:
                    return null;
            }

            return text is not null && IsUsable(text) ? text : null;
        }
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
