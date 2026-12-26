using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Json;
using HomeBlaze.Services.Display;
using HomeBlaze.Virtual.Dictionaries;
using HomeBlaze.Virtual.Json;
using HomeBlaze.Virtual.Model;
using HomeBlaze.Virtual.Validation;

namespace HomeBlaze.Virtual.Http;

/// <summary>
/// Reads a source once and evaluates queries on its answer, for the editor of an HTTP subject, with the reader, the limits
/// and the converter of the subject.
/// </summary>
public static class HttpSourcePreview
{
    private const string NoValueText = "No value";
    private const int MaximumPreviewKeys = 10;

    private static readonly HttpSourceReader Reader = new(HttpSourceReader.CreateClient(), TimeProvider.System);

    /// <summary>
    /// Reads the source once. A source that is not valid is not read, and its issue is the error of the answer. Never
    /// throws for a failed read; its error does not contain the URL.
    /// </summary>
    /// <exception cref="OperationCanceledException">The caller canceled.</exception>
    public static Task<HttpSourceAnswer> FetchAsync(HttpSource source, CancellationToken cancellationToken) =>
        FetchAsync(Reader, source, cancellationToken);

    internal static async Task<HttpSourceAnswer> FetchAsync(HttpSourceReader reader, HttpSource source, CancellationToken cancellationToken)
    {
        // Any valid name, as only the source itself is checked.
        if (HttpSourceValidator.Validate("Source", source) is { } issue)
        {
            return new HttpSourceAnswer(issue.Message);
        }

        try
        {
            using var document = await reader.ReadAsync(new Uri(source.Url!, UriKind.Absolute), cancellationToken).ConfigureAwait(false);

            // The element of the reader, so that a query sees the same bytes as in the subject, also where they are not valid UTF-8.
            return new HttpSourceAnswer(document.RootElement.Clone());
        }
        catch (HttpSourceException exception)
        {
            return new HttpSourceAnswer(exception.Message);
        }
    }

    /// <summary>
    /// Evaluates a query with its aggregate on the answer. True with the value as text, as the subject converts it to the
    /// data type, with invariant formatting, or "No value" when there is none, such as for a field that is missing or null;
    /// false with the error of the query or of the answer. Never throws.
    /// </summary>
    public static bool TryEvaluate(HttpSourceAnswer answer, string query, VirtualAggregate? aggregate, VirtualDataType dataType, out string text)
    {
        if (answer.Error is { } answerError)
        {
            text = answerError;
            return false;
        }

        return TryEvaluateOn(answer.Root!.Value, query, aggregate, dataType, out text);
    }

    /// <summary>
    /// Reads the items of a dictionary from the answer as the subject does. True with the number of items, their first
    /// ten keys in the order of the answer and what was skipped, such as "2 items: 15, 1; skipped 1 item without a usable
    /// key"; false with the error of the answer, of the query, of the key (prefixed with "Key: " when it does not parse)
    /// or of the read, such as "The query finds no array.". Never throws.
    /// </summary>
    public static bool TryEvaluateDictionary(HttpSourceAnswer answer, string query, string key, out string text)
    {
        if (!TryRead(answer, query, key, out var read, out var error))
        {
            text = error;
            return false;
        }

        text = GetDictionaryText(read);
        return true;
    }

    /// <summary>
    /// Like <see cref="TryEvaluate"/> for an item entry of a dictionary: evaluates the item query with its aggregate on the
    /// first item with a usable key, in the order of the answer. False with "The dictionary has no usable item." when
    /// there is none, or with the error of the answer, of a query or of the read. Never throws.
    /// </summary>
    public static bool TryEvaluateItem(
        HttpSourceAnswer answer, string query, string key, string itemQuery, VirtualAggregate? aggregate, VirtualDataType dataType, out string text)
    {
        if (!TryRead(answer, query, key, out var read, out var error))
        {
            text = error;
            return false;
        }

        if (read.Items!.Count == 0)
        {
            text = "The dictionary has no usable item.";
            return false;
        }

        return TryEvaluateOn(read.Items.GetAt(0).Value, itemQuery, aggregate, dataType, out text);
    }

    // A read with items, which are valid as long as the answer, or the error of the answer, of a query or of the read.
    private static bool TryRead(
        HttpSourceAnswer answer, string query, string key, [NotNullWhen(true)] out JsonDictionaryRead? read, [NotNullWhen(false)] out string? error)
    {
        read = null;
        error = answer.Error;
        if (error is not null || !JsonDictionaryRead.TryParseQueries(query, key, out var parsedQuery, out var parsedKey, out error))
        {
            return false;
        }

        var dictionaryRead = JsonDictionaryRead.Read(answer.Root!.Value, parsedQuery, parsedKey);
        error = dictionaryRead.Error;
        if (error is not null)
        {
            return false;
        }

        read = dictionaryRead;
        return true;
    }

    // Such as "12 items: 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, ...", with the first keys only.
    private static string GetDictionaryText(JsonDictionaryRead read)
    {
        var items = read.Items!;
        var text = new StringBuilder(JsonDictionaryRead.DescribeItemCount(items.Count));
        for (var index = 0; index < Math.Min(items.Count, MaximumPreviewKeys); index++)
        {
            text.Append(index == 0 ? ": " : ", ").Append(items.GetAt(index).Key);
        }

        if (items.Count > MaximumPreviewKeys)
        {
            text.Append(", ...");
        }

        if (read.Skipped is { } skipped)
        {
            text.Append("; skipped ").Append(skipped);
        }

        return text.ToString();
    }

    private static bool TryEvaluateOn(JsonElement document, string query, VirtualAggregate? aggregate, VirtualDataType dataType, out string text)
    {
        if (!Enum.IsDefined(dataType))
        {
            text = "The data type is not known.";
            return false;
        }

        if (!JsonQuery.TryParse(query, aggregate, out var parsed, out var parseError))
        {
            text = parseError;
            return false;
        }

        var result = parsed.Evaluate(document, dataType);
        if (result.Error is { } error)
        {
            text = error;
            return false;
        }

        text = result.Value is null ? NoValueText : RawValueFormatter.Format(result.Value);
        return true;
    }
}
