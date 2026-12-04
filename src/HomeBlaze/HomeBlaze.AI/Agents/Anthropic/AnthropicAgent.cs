using System.ComponentModel;
using HomeBlaze.Abstractions.Attributes;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.AI.Agents.Anthropic;

/// <summary>
/// An agent that calls the Anthropic API with an API key and runs the tool loop in-process.
/// </summary>
/// <remarks>
/// Requests go to the URL in the <c>ANTHROPIC_BASE_URL</c> environment variable when it is set, for example a proxy,
/// and carry the API key there.
/// </remarks>
[Category("AI")]
[Description("AI agent using the Anthropic API with an API key.")]
[InterceptorSubject]
public partial class AnthropicAgent : ChatClientAgentBase
{
    public AnthropicAgent(AgentServices services, ILogger<AnthropicAgent> logger)
        : base(services, logger)
    {
    }

    /// <summary>The Anthropic API key.</summary>
    [Configuration(IsSecret = true)]
    public partial string? ApiKey { get; set; }

    /// <inheritdoc />
    public override IReadOnlyList<AgentBackendTool> SupportedBackendTools => AgentBackendTool.WebTools;

    /// <inheritdoc />
    public override async Task<IAgentBackend> CreateBackendAsync(AgentBackendContext context, CancellationToken cancellationToken)
    {
        var backend = CreateBackend(context);
        await backend.LoadSessionAsync(cancellationToken);
        return backend;
    }

    /// <summary>Creates the backend of one agent; tests substitute it.</summary>
    protected virtual AnthropicBackend CreateBackend(AgentBackendContext context) => new(this, context);
}
