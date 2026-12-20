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
        if (HttpSourceValidator.Validate(new Dictionary<string, HttpSource> { ["source"] = source }) is [var issue, ..])
        {
            return new HttpSourceAnswer(null, issue.Message);
        }

        try
        {
            using var document = await reader.ReadAsync(new Uri(source.Url!, UriKind.Absolute), cancellationToken).ConfigureAwait(false);
            return new HttpSourceAnswer(document.RootElement.Clone());
        }
        catch (HttpSourceException exception)
        {
            return new HttpSourceAnswer(null, exception.Message);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // The message of the exception is left out, as it can contain the URL.
            return new HttpSourceAnswer(null, $"The read failed unexpectedly ({exception.GetType().Name}).");
        }
    }

    /// <summary>
    /// Evaluates a query on the answer. True with the value as text, as the subject converts it to the data type, with
    /// invariant formatting, or "No value" when there is none, such as for a field that is missing or null; false with the
    /// error of the query or of the answer. Never throws.
    /// </summary>
    public static bool TryEvaluate(HttpSourceAnswer answer, string query, VirtualDataType dataType, out string text)
    {
        text = GetError(answer, dataType) ?? string.Empty;
        if (text.Length > 0)
        {
            return false;
        }

        if (!JsonQuery.TryParse(query, out var parsed, out var parseError))
        {
            text = parseError;
            return false;
        }

        if (!parsed.TryEvaluate(answer.Root!.Value, dataType, out var value, out var evaluateError))
        {
            text = evaluateError;
            return false;
        }

        text = value is null ? NoValueText : RawValueFormatter.Format(value);
        return true;
    }

    // Why no query can be evaluated on the answer, or null.
    private static string? GetError(HttpSourceAnswer answer, VirtualDataType dataType)
    {
        if (answer.Error is { } error)
        {
            return error;
        }

        if (!Enum.IsDefined(dataType))
        {
            return "The data type is not known.";
        }

        return answer.Root is null ? "The answer is not JSON." : null;
    }
}
