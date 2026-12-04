using HomeBlaze.Abstractions.Attributes;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.AI.Agents;

/// <summary>
/// Base of the agents whose turns run on a <see cref="ChatClientBackend"/>; the agent is its own provider.
/// </summary>
[InterceptorSubject]
public abstract partial class ChatClientAgentBase : LlmAgentBase, ILlmProvider
{
    protected ChatClientAgentBase(AgentServices services, ILogger logger)
        : base(services, logger)
    {
        MaxTokens = 16000;
        HistoryTokenBudget = 100_000;
    }

    /// <summary>Output token limit per model request, including thinking tokens.</summary>
    [Configuration]
    public partial int MaxTokens { get; set; }

    /// <summary>
    /// Input tokens of a chat request above which older chat messages are summarized; zero or less never summarizes.
    /// </summary>
    [Configuration]
    public partial int HistoryTokenBudget { get; set; }

    /// <inheritdoc />
    public string SessionKind => "chat-history";

    /// <inheritdoc />
    public abstract IReadOnlyList<AgentBackendTool> SupportedBackendTools { get; }

    /// <inheritdoc />
    public bool RequiresModel => true;

    event Action? ILlmProvider.ConfigurationChanged
    {
        add
        {
            // Never raised: the agent applies its own configuration.
        }

        remove
        {
            // Nothing was added.
        }
    }

    /// <inheritdoc />
    public abstract Task<IAgentBackend> CreateBackendAsync(AgentBackendContext context, CancellationToken cancellationToken);

    private protected override ILlmProvider ResolveProvider() => this;
}
