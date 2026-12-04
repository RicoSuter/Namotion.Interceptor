using System.Text.Json;

namespace HomeBlaze.AI.Agents;

/// <summary>
/// Reads the error object of an API error response, <c>{"error":{"message":"...","code":"..."}}</c>, the shape the
/// Anthropic API, the OpenAI API and compatible servers use.
/// </summary>
internal static class ApiErrorBody
{
    /// <summary>Returns <c>error.message</c>, or null when the body has none.</summary>
    public static string? TryGetMessage(string? json) => TryGetString(json, "message");

    /// <summary>Returns <c>error.code</c>, or null when the body has none.</summary>
    public static string? TryGetCode(string? json) => TryGetString(json, "code");

    private static string? TryGetString(string? json, string name)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind == JsonValueKind.Object &&
                document.RootElement.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object)
            {
                return error.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                    ? value.GetString()
                    : null;
            }
        }
        catch (JsonException)
        {
            // Not an error object; the caller describes the failure without it.
        }

        return null;
    }
}
