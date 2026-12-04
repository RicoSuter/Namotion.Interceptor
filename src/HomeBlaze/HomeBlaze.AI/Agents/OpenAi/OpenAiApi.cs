namespace HomeBlaze.AI.Agents.OpenAi;

/// <summary>
/// The API an <see cref="OpenAiBackend"/> calls.
/// </summary>
public enum OpenAiApi
{
    /// <summary>Chat Completions (<c>/chat/completions</c>), which OpenAI, Azure and local servers support.</summary>
    ChatCompletions,

    /// <summary>
    /// Responses (<c>/responses</c>) without stored state, which keeps the reasoning of reasoning models between the
    /// tool calls of a turn. Its .NET client is a preview.
    /// </summary>
    Responses
}
