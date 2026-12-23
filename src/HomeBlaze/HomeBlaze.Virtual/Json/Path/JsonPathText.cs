using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace HomeBlaze.Virtual.Json.Path;

/// <summary>Reads the text of a JSON string value.</summary>
internal static class JsonPathText
{
    /// <summary>Reads a string value. False when it has an unpaired surrogate escape and so cannot be read.</summary>
    public static bool TryGetText(JsonElement element, [NotNullWhen(true)] out string? text)
    {
        try
        {
            text = element.GetString()!;
            return true;
        }
        catch (InvalidOperationException)
        {
            text = null;
            return false;
        }
    }
}
