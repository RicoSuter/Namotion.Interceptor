using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using HomeBlaze.Virtual.Json;

namespace HomeBlaze.Virtual.Http;

/// <summary>What a source answered to one read, for the editor; see <see cref="HttpSourcePreview"/>. Immutable.</summary>
public sealed class HttpSourceAnswer
{
    private const int ShownCharacters = 102_400;
    private const string CutNote = "\n(Only the first 100 KB of the answer are shown.)";

    /// <summary>Creates an answer of a JSON text, or of an error.</summary>
    /// <param name="json">The whole JSON text that was read, or null when the read failed.</param>
    /// <param name="error">Why the read failed, or null.</param>
    /// <exception cref="ArgumentException">Not exactly one of <paramref name="json"/> and <paramref name="error"/> is set.</exception>
    public HttpSourceAnswer(string? json, string? error)
        : this(json, error, json is null ? null : TryParse(json))
    {
        if ((json is null) == (error is null))
        {
            throw new ArgumentException("An answer has either JSON or an error.", nameof(json));
        }
    }

    // The element of the reader, so that a query sees the same bytes as in the subject, also where they are not valid UTF-8.
    internal HttpSourceAnswer(JsonElement root)
        : this(Encoding.UTF8.GetString(JsonMarshal.GetRawUtf8Value(root)), null, root)
    {
    }

    private HttpSourceAnswer(string? json, string? error, JsonElement? root)
    {
        Json = json;
        Error = error;
        Root = root;
        if (json is not null)
        {
            var text = JsonIndenter.Indent(json, ShownCharacters, out var isCut);
            DisplayText = isCut ? text + CutNote : text;
        }
    }

    /// <summary>The whole JSON text that was read, or null when the read failed.</summary>
    public string? Json { get; }

    /// <summary>Why the read failed, for the user and without the URL of the source, or null.</summary>
    public string? Error { get; }

    /// <summary>
    /// The JSON text indented and cut to 100 KB, with a note at the end when it was cut, for display; null when the read
    /// failed.
    /// </summary>
    public string? DisplayText { get; }

    /// <summary>The parsed answer, which needs no disposing; null when the read failed or the text is not JSON.</summary>
    internal JsonElement? Root { get; }

    private static JsonElement? TryParse(string json)
    {
        try
        {
            return JsonElement.Parse(json);
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException)
        {
            return null;
        }
    }
}
