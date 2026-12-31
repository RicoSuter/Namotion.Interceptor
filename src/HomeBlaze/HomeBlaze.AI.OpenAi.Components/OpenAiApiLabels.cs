namespace HomeBlaze.AI.OpenAi.Components;

/// <summary>
/// Operator-facing labels of the API of an OpenAI-compatible provider.
/// </summary>
internal static class OpenAiApiLabels
{
    /// <summary>The values in the order the edit form offers them.</summary>
    public static readonly OpenAiApi[] Values = Enum.GetValues<OpenAiApi>();

    /// <summary>Returns the label of an API.</summary>
    public static string Format(OpenAiApi api) => api switch
    {
        OpenAiApi.ChatCompletions => "Chat Completions",
        OpenAiApi.Responses => "Responses (preview)",
        _ => api.ToString()
    };
}
