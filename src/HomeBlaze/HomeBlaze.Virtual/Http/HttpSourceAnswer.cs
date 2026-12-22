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

    /// <summary>Creates the answer of a successful read.</summary>
    /// <param name="root">
    /// The parsed answer, which is kept: one that needs no disposing, such as of <c>JsonElement.Parse</c> or
    /// <see cref="JsonElement.Clone"/>, not an element of a <see cref="JsonDocument"/> that is disposed.
    /// </param>
    public HttpSourceAnswer(JsonElement root)
    {
        Root = root;
        var text = JsonIndenter.Indent(Encoding.UTF8.GetString(JsonMarshal.GetRawUtf8Value(root)), ShownCharacters, out var isCut);
        DisplayText = isCut ? text + CutNote : text;
    }

    /// <summary>Creates the answer of a failed read.</summary>
    /// <param name="error">Why the read failed, for the user and without the URL of the source.</param>
    public HttpSourceAnswer(string error)
    {
        ArgumentNullException.ThrowIfNull(error);
        Error = error;
    }

    /// <summary>Why the read failed, for the user and without the URL of the source, or null.</summary>
    public string? Error { get; }

    /// <summary>
    /// The JSON text indented and cut to 100 KB, with a note at the end when it was cut, for display; null when the read
    /// failed.
    /// </summary>
    public string? DisplayText { get; }

    /// <summary>The parsed answer; null when the read failed.</summary>
    internal JsonElement? Root { get; }
}
