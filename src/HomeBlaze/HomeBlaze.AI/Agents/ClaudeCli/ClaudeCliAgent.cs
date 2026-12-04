using System.ComponentModel;
using HomeBlaze.Abstractions.Attributes;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.AI.Agents.ClaudeCli;

/// <summary>
/// An agent that runs on the Claude subscription of the user HomeBlaze runs as, through the locally installed
/// and logged-in <c>claude</c> CLI. Claude Code runs the tool loop and reaches the graph tools through the
/// scoped agent MCP route.
/// </summary>
[Category("AI")]
[Description("AI agent running on your Claude subscription through the locally installed claude CLI.")]
[InterceptorSubject]
public partial class ClaudeCliAgent : LlmAgentBase, ILlmProvider
{
    public ClaudeCliAgent(AgentServices services, ILogger<ClaudeCliAgent> logger)
        : base(services, logger)
    {
        CliPath = "claude";
    }

    /// <summary>The CLI executable; a bare name is resolved through PATH.</summary>
    [Configuration]
    public partial string CliPath { get; set; }

    /// <summary>The model used when the main model is overloaded.</summary>
    [Configuration]
    public partial string? FallbackModel { get; set; }

    /// <inheritdoc />
    public string SessionKind => "claude-cli";

    /// <inheritdoc />
    public IReadOnlyList<AgentBackendTool> SupportedBackendTools => AgentBackendTool.WebTools;

    /// <inheritdoc />
    public bool RequiresModel => false;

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
    public async Task<IAgentBackend> CreateBackendAsync(AgentBackendContext context, CancellationToken cancellationToken)
    {
        var backend = new ClaudeCliBackend(this, context);
        await backend.LoadSessionAsync(cancellationToken);
        return backend;
    }

    private protected override ILlmProvider ResolveProvider() => this;
}

/// <summary>The session file of a <see cref="ClaudeCliBackend"/>.</summary>
internal sealed record ClaudeCliSessionFile(string SessionId);
