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
    public ClaudeCliProvider()
    {
        CliPath = "claude";
    }

    [Configuration]
    public partial string? Name { get; set; }

    /// <summary>The CLI executable; a bare name is resolved through PATH.</summary>
    [Configuration]
    public partial string CliPath { get; set; }

    /// <summary>The model used when the main model is overloaded.</summary>
    [Configuration]
    public partial string? FallbackModel { get; set; }

    /// <summary>The model of agents that set none; empty for the default of the CLI.</summary>
    [Configuration]
    public partial string? Model { get; set; }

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
    public event Action? ConfigurationChanged;

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken)
    {
        ConfigurationChanged?.Invoke();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task<IAgentBackend> CreateBackendAsync(AgentBackendContext context, CancellationToken cancellationToken)
    {
        var backend = new ClaudeCliBackend(this, context);
        await backend.LoadSessionAsync(cancellationToken);
        return backend;
    }
}
