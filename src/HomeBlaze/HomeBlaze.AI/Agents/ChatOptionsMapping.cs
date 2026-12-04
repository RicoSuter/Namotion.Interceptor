using Microsoft.Extensions.AI;
using Namotion.Interceptor.Mcp;

namespace HomeBlaze.AI.Agents;

/// <summary>
/// Maps agent settings to the Microsoft.Extensions.AI chat options that every provider shares.
/// </summary>
internal static class ChatOptionsMapping
{
    /// <summary>Converts the tools of a turn to the functions the model may call.</summary>
    public static List<AITool> ToAITools(IReadOnlyList<McpToolInfo> tools)
    {
        var aiTools = new List<AITool>(tools.Count);
        foreach (var tool in tools)
        {
            aiTools.Add(tool.ToAIFunction());
        }

        return aiTools;
    }

    /// <summary>
    /// Returns the reasoning options of <paramref name="effort"/>, or null for no effort. <see cref="AgentEffort.ExtraHigh"/>
    /// and <see cref="AgentEffort.Max"/> both map to <see cref="ReasoningEffort.ExtraHigh"/>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="effort"/> is not a defined value.</exception>
    public static ReasoningOptions? ToReasoning(AgentEffort? effort) => effort switch
    {
        null => null,
        AgentEffort.Low => new ReasoningOptions { Effort = ReasoningEffort.Low },
        AgentEffort.Medium => new ReasoningOptions { Effort = ReasoningEffort.Medium },
        AgentEffort.High => new ReasoningOptions { Effort = ReasoningEffort.High },
        AgentEffort.ExtraHigh or AgentEffort.Max => new ReasoningOptions { Effort = ReasoningEffort.ExtraHigh },
        _ => throw new ArgumentOutOfRangeException(nameof(effort), effort, null)
    };
}
