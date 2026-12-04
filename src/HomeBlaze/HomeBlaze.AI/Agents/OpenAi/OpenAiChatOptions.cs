using Microsoft.Extensions.AI;
using Namotion.Interceptor.Mcp;

namespace HomeBlaze.AI.Agents.OpenAi;

/// <summary>
/// Builds the chat options of an <see cref="OpenAiAgent"/>.
/// </summary>
internal static class OpenAiChatOptions
{
    /// <summary>
    /// Creates the options of the model requests of a turn. <paramref name="maxOutputTokens"/> is sent as
    /// <c>max_completion_tokens</c> or <c>max_output_tokens</c>, an effort as <c>reasoning_effort</c> or
    /// <c>reasoning.effort</c>, and Responses requests store nothing at the provider.
    /// </summary>
    public static ChatOptions Create(OpenAiApi api, string model, int maxOutputTokens, AgentEffort? effort, IReadOnlyList<McpToolInfo> tools)
    {
        var options = new ChatOptions
        {
            ModelId = model,
            MaxOutputTokens = maxOutputTokens,
            Tools = ChatOptionsMapping.ToAITools(tools),
            // Null without an effort, so nothing is sent: OpenAI rejects an effort for models without reasoning.
            Reasoning = ChatOptionsMapping.ToReasoning(effort)
        };

        return api == OpenAiApi.Responses ? OpenAiResponses.WithStatelessRequests(options) : options;
    }

    /// <summary>Creates the options of the request that summarizes the chat history, without a reasoning effort.</summary>
    public static ChatOptions CreateSummary(OpenAiApi api, string model, int maxOutputTokens)
    {
        var options = new ChatOptions { ModelId = model, MaxOutputTokens = maxOutputTokens };
        return api == OpenAiApi.Responses ? OpenAiResponses.WithStatelessRequests(options) : options;
    }
}
