using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using HomeBlaze.Services.Display;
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
            return new HttpSourceAnswer(issue);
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
    /// Evaluates a query on the answer. True with the value as text, as the subject converts it to the data type, with
    /// invariant formatting, or "No value" when there is none, such as for a field that is missing or null; false with the
    /// error of the query or of the answer. Never throws.
    /// </summary>
    public static bool TryEvaluate(HttpSourceAnswer answer, string query, VirtualDataType dataType, out string text)
    {
        if (answer.Error is { } answerError)
        {
            text = answerError;
            return false;
        }

        return EvaluateOn(answer.Root!.Value, query, dataType, out text);
    }

    /// <summary>
    /// Reads the list that a query finds in the answer, with the keys of its items. False with the error of the answer, of
    /// the query, of the key (prefixed with "Key: ") or of the result, such as a result that is not a list. Never throws.
    /// </summary>
    public static bool TryEvaluateList(HttpSourceAnswer answer, string query, string key, out HttpListPreview? preview, out string? error)
    {
        preview = null;
        error = answer.Error;
        if (error is not null)
        {
            return false;
        }

        if (!TryParseListQueries(query, key, out var parsedQuery, out var parsedKey, out error))
        {
            return false;
        }

        using var read = JsonListReader.Read(answer.Root!.Value, parsedQuery, parsedKey);
        if (read.Error is { } readError)
        {
            error = readError;
            return false;
        }

        preview = new HttpListPreview([.. read.Items.Select(item => item.Key)], read.DescribeSkipped());
        return true;
    }

    /// <summary>
    /// Like <see cref="TryEvaluate"/>, on the first item of the list that has a usable key. False with "The list has no
    /// usable item." when there is none, or with the error of the answer, of a query or of the list.
    /// </summary>
    public static bool TryEvaluateItem(
        HttpSourceAnswer answer, string query, string key, string itemQuery, VirtualDataType dataType, out string text)
    {
        if (answer.Error is { } answerError)
        {
            text = answerError;
            return false;
        }

        if (!TryParseListQueries(query, key, out var parsedQuery, out var parsedKey, out var queryError))
        {
            text = queryError;
            return false;
        }

        using var read = JsonListReader.Read(answer.Root!.Value, parsedQuery, parsedKey);
        if (read.Error is { } readError)
        {
            text = readError;
            return false;
        }

        if (read.Items.IsDefaultOrEmpty)
        {
            text = "The list has no usable item.";
            return false;
        }

        return EvaluateOn(read.Items[0].Value, itemQuery, dataType, out text);
    }

    private static bool TryParseListQueries(
        string query, string key, [NotNullWhen(true)] out JsonQuery? parsedQuery, [NotNullWhen(true)] out JsonQuery? parsedKey, [NotNullWhen(false)] out string? error)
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

    private static bool EvaluateOn(JsonElement document, string query, VirtualDataType dataType, out string text)
    {
        if (!Enum.IsDefined(dataType))
        {
            text = "The data type is not known.";
            return false;
        }

        if (!JsonQuery.TryParse(query, out var parsed, out var parseError))
        {
            text = parseError;
            return false;
        }

        if (!parsed.TryEvaluate(document, dataType, out var value, out var evaluateError))
        {
            text = evaluateError;
            return false;
        }

        text = value is null ? NoValueText : RawValueFormatter.Format(value);
        return true;
    }
}
