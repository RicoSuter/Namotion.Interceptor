using HomeBlaze.AI.Agents.OpenAi;

namespace HomeBlaze.AI.Blazor;

/// <summary>
/// Operator-facing labels of the API of an OpenAI-compatible agent.
/// </summary>
internal static class OpenAiApiLabels
{
    /// <summary>The values in the order the edit form offers them.</summary>
    public static readonly OpenAiApi[] Values = [OpenAiApi.ChatCompletions, OpenAiApi.Responses];

    /// <summary>Returns the label of an API.</summary>
    public static string Format(OpenAiApi api) => api switch
    {
        OpenAiApi.ChatCompletions => "Chat Completions",
        OpenAiApi.Responses => "Responses (preview)",
        _ => api.ToString()
    };
}
