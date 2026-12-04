using System.ComponentModel;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.AI.Agents;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.AI.Anthropic;

/// <summary>A connection to the Anthropic API with an API key.</summary>
/// <remarks>
/// Requests go to the URL in the <c>ANTHROPIC_BASE_URL</c> environment variable when it is set, for example a proxy,
/// and carry the API key there.
/// </remarks>
[Category("AI")]
[Description("LLM provider for the Anthropic API with an API key.")]
[InterceptorSubject]
public partial class AnthropicProvider : IConfigurable, ITitleProvider, IIconProvider, ILlmProvider
{
    public AnthropicProvider()
    {
        MaxTokens = 16000;
        HistoryTokenBudget = 100_000;
    }

    [Configuration]
    public partial string? Name { get; set; }

    /// <summary>The Anthropic API key.</summary>
    [Configuration(IsSecret = true)]
    public partial string? ApiKey { get; set; }

    /// <summary>The model of agents that set none.</summary>
    [Configuration]
    public partial string? Model { get; set; }

    /// <summary>Output token limit per model request, including thinking tokens.</summary>
    [Configuration]
    public partial int MaxTokens { get; set; }

    /// <summary>
    /// Input tokens of a chat request above which older chat messages are summarized; zero or less never summarizes.
    /// </summary>
    [Configuration]
    public partial int HistoryTokenBudget { get; set; }

    [Derived]
    public string? Title => Name ?? "Anthropic";

    public string? IconName => "Hub";

    /// <inheritdoc />
    public string SessionKind => "chat-history";

    /// <inheritdoc />
    public IReadOnlyList<AgentBackendTool> SupportedBackendTools => AgentBackendTool.WebTools;

    /// <inheritdoc />
    public bool RequiresModel => true;

    /// <inheritdoc />
    public event Action? ConfigurationChanged;

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken)
    {
        ConfigurationChanged?.Invoke();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task<IAgentBackend> CreateBackendAsync(AgentBackendContext context, CancellationToken cancellationToken)
    {
        var backend = CreateBackend(context);
        await backend.LoadSessionAsync(cancellationToken);
        return backend;
    }

    /// <summary>Creates the backend of one agent; tests substitute it.</summary>
    protected virtual AnthropicBackend CreateBackend(AgentBackendContext context) => new(this, context);
}
