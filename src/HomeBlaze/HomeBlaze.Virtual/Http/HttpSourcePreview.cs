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

        if (!parsed.TryEvaluate(answer.Root!.Value, dataType, out var value, out var evaluateError))
        {
            text = evaluateError;
            return false;
        }

        text = value is null ? NoValueText : RawValueFormatter.Format(value);
        return true;
    }
}
