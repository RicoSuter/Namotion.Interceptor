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
    private readonly LlmProviderActivity _activity;

    public AnthropicProvider()
    {
        MaxTokens = 16000;
        HistoryTokenBudget = 100_000;
        _activity = new LlmProviderActivity(
            count => ActiveAgentCount = count,
            (inputTokens, outputTokens) =>
            {
                InputTokenCount = inputTokens;
                OutputTokenCount = outputTokens;
            });
    }

    [Configuration]
    public partial string? Name { get; set; }

    /// <summary>The Anthropic API key.</summary>
    [Configuration(IsSecret = true)]
    public partial string? ApiKey { get; set; }

    /// <summary>The model of agents that set none.</summary>
    [Configuration]
    [State("Default model", Position = 1)]
    public partial string? Model { get; set; }

    /// <summary>Output token limit per model request, including thinking tokens.</summary>
    [Configuration]
    [State("Max output tokens", Position = 3)]
    public partial int MaxTokens { get; set; }

    /// <summary>
    /// Input tokens of a chat request above which older chat messages are summarized; zero or less never summarizes.
    /// </summary>
    [Configuration]
    [State("History token budget", Position = 4)]
    public partial int HistoryTokenBudget { get; set; }

    /// <summary>
    /// The number of agents that hold a session on the provider: those that ran a turn on it since they started, until
    /// they stop or run a turn on another provider.
    /// </summary>
    [State("Agents with a session", Position = 10)]
    public partial int ActiveAgentCount { get; private set; }

    /// <summary>The input tokens, including cache reads and writes, of the model calls of all agents since the provider was created.</summary>
    [State("Input tokens (since start)", IsCumulative = true, Position = 11)]
    public partial long InputTokenCount { get; private set; }

    /// <summary>The output tokens of the model calls of all agents since the provider was created.</summary>
    [State("Output tokens (since start)", IsCumulative = true, Position = 12)]
    public partial long OutputTokenCount { get; private set; }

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
    public event Action? ConfigurationChanged
    {
        add => _activity.AddConfigurationChangedHandler(value);
        remove => _activity.RemoveConfigurationChangedHandler(value);
    }

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken)
    {
        _activity.RaiseConfigurationChanged();
        return Task.CompletedTask;
    }

    /// <summary>Adds the tokens of a model call of one of its backends to the counters.</summary>
    internal void RecordUsage(AgentUsage? usage) => _activity.RecordUsage(usage);

    /// <inheritdoc />
    public async Task<IAgentBackend> CreateBackendAsync(AgentBackendContext context, CancellationToken cancellationToken)
    {
        var backend = CreateBackend(context);
        await backend.LoadSessionAsync(cancellationToken);
        return backend;
    }

    /// <summary>Creates the backend of one agent; tests substitute it.</summary>
    internal virtual AnthropicBackend CreateBackend(AgentBackendContext context) => new(this, context);
}
