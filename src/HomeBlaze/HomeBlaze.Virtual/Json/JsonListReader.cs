using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;

namespace HomeBlaze.Virtual.Json;

/// <summary>Reads the items of a list and their keys from an answer.</summary>
internal static class JsonListReader
{
    public const int MaximumItems = 500;

    /// <summary>Evaluates the list query on the document and the key query on each item. Never throws. The caller disposes the result. The items stay valid after the source document is disposed.</summary>
    public static JsonListRead Read(JsonElement document, JsonQuery query, JsonQuery key)
    {
        if (!query.TryTransform(document, out var result))
        {
            return Failed(null, "The query could not be applied to the answer.");
        }

        var root = result.RootElement;
        switch (root.ValueKind)
        {
            case JsonValueKind.Array:
                break;
            case JsonValueKind.Null:
            case JsonValueKind.Undefined:
                return Failed(result, "The query finds no list.");
            case JsonValueKind.Object:
                return Failed(result, "The result is an object, not a list. Append \".*\" to the query to take its values.");
            default:
                return Failed(result, "The result is not a list.");
        }

        try
        {
            var items = ImmutableArray.CreateBuilder<KeyValuePair<string, JsonElement>>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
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
                else if (!seen.Add(text))
                {
                    duplicates++;
                }
                else
                {
                    items.Add(new KeyValuePair<string, JsonElement>(text, item));
                }
            }

            return new JsonListRead(result, items.ToImmutable(), null, withoutKey, duplicates, overLimit);
        }
        catch
        {
            result.Dispose();
            throw;
        }
    }

    private static JsonListRead Failed(JsonDocument? document, string error)
    {
        return new JsonListRead(document, default, error, 0, 0, 0);
    }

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
