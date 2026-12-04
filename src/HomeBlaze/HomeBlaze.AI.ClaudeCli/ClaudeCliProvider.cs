using System.ComponentModel;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.AI.Agents;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.AI.ClaudeCli;

/// <summary>
/// The Claude subscription of the user HomeBlaze runs as, through the locally installed and logged-in <c>claude</c>
/// CLI. Claude Code runs the tool loop and reaches the graph tools through the scoped agent MCP route.
/// </summary>
[Category("AI")]
[Description("LLM provider running on your Claude subscription through the locally installed claude CLI.")]
[InterceptorSubject]
public partial class ClaudeCliProvider : IConfigurable, ITitleProvider, IIconProvider, ILlmProvider
{
    private readonly LlmProviderActivity _activity;

    public ClaudeCliProvider()
    {
        CliPath = "claude";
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

    /// <summary>The CLI executable; a bare name is resolved through PATH.</summary>
    [Configuration]
    public partial string CliPath { get; set; }

    /// <summary>The model used when the main model is overloaded.</summary>
    [Configuration]
    [State("Fallback model", Position = 2)]
    public partial string? FallbackModel { get; set; }

    /// <summary>The model of agents that set none; empty for the default of the CLI.</summary>
    [Configuration]
    [State("Default model", Position = 1)]
    public partial string? Model { get; set; }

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
    public string? Title => Name ?? "Claude CLI";

    public string? IconName => "Hub";

    /// <inheritdoc />
    public string SessionKind => "claude-cli";

    /// <inheritdoc />
    public IReadOnlyList<AgentBackendTool> SupportedBackendTools => AgentBackendTool.WebTools;

    /// <inheritdoc />
    public bool RequiresModel => false;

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
        var backend = new ClaudeCliBackend(this, context);
        await backend.LoadSessionAsync(cancellationToken);
        return backend;
    }
}
