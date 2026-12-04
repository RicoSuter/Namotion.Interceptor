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
        var aiTools = new List<AITool>(tools.Count);
        foreach (var tool in tools)
        {
            aiTools.Add(tool.ToAIFunction());
        }

        var options = new ChatOptions
        {
            ModelId = model,
            MaxOutputTokens = maxOutputTokens,
            Tools = aiTools
        };

        // Without an effort nothing is sent: OpenAI rejects an effort for models without reasoning.
        if (effort is { } value)
        {
            options.Reasoning = new ReasoningOptions
            {
                Effort = value switch
                {
                    AgentEffort.Low => ReasoningEffort.Low,
                    AgentEffort.Medium => ReasoningEffort.Medium,
                    AgentEffort.High => ReasoningEffort.High,
                    AgentEffort.ExtraHigh or AgentEffort.Max => ReasoningEffort.ExtraHigh,
                    _ => throw new ArgumentOutOfRangeException(nameof(effort), effort, null)
                }
            };
        }

        return api == OpenAiApi.Responses ? OpenAiResponses.WithStatelessRequests(options) : options;
    }

    /// <summary>Creates the options of the request that summarizes the chat history, without a reasoning effort.</summary>
    public static ChatOptions CreateSummary(OpenAiApi api, string model, int maxOutputTokens)
    {
        var options = new ChatOptions { ModelId = model, MaxOutputTokens = maxOutputTokens };
        return api == OpenAiApi.Responses ? OpenAiResponses.WithStatelessRequests(options) : options;
    }
}
