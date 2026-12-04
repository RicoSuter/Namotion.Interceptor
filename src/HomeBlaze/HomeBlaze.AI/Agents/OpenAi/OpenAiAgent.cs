using System.ComponentModel;
using HomeBlaze.Abstractions.Attributes;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.AI.Agents.OpenAi;

/// <summary>
/// An agent that calls an OpenAI-compatible API, such as OpenAI, Azure AI Foundry or a local server, and runs the
/// tool loop in-process.
/// </summary>
[Category("AI")]
[Description("AI agent using an OpenAI-compatible API: OpenAI, Azure AI Foundry or a local server such as Ollama.")]
[InterceptorSubject]
public partial class OpenAiAgent : ChatClientAgentBase
{
    /// <summary>The endpoint used when <see cref="Endpoint"/> is empty.</summary>
    public const string DefaultEndpoint = "https://api.openai.com/v1";

    /// <summary>The URI of <see cref="DefaultEndpoint"/>.</summary>
    internal static readonly Uri DefaultEndpointUri = new(DefaultEndpoint);

    public OpenAiAgent(AgentServices services, ILogger<OpenAiAgent> logger)
        : base(services, logger)
    {
    }

    /// <summary>
    /// The base URL of the API, for example <c>https://my-resource.openai.azure.com/openai/v1/</c> or
    /// <c>http://localhost:11434/v1</c>; empty for <see cref="DefaultEndpoint"/>.
    /// </summary>
    [Configuration]
    public partial string? Endpoint { get; set; }

    /// <summary>The API key; empty for a server that needs none.</summary>
    [Configuration(IsSecret = true)]
    public partial string? ApiKey { get; set; }

    /// <summary>The API the agent calls.</summary>
    [Configuration]
    public partial OpenAiApi Api { get; set; }

    /// <inheritdoc />
    public override IReadOnlyList<AgentBackendTool> SupportedBackendTools => [];

    /// <summary>Returns whether <paramref name="endpoint"/> is empty or an absolute <c>http</c> or <c>https</c> URL.</summary>
    public static bool IsValidEndpoint(string? endpoint) => ParseEndpoint(endpoint) is not null;

    /// <inheritdoc />
    public override async Task<IAgentBackend> CreateBackendAsync(AgentBackendContext context, CancellationToken cancellationToken)
    {
        var backend = CreateBackend(context);
        await backend.LoadSessionAsync(cancellationToken);
        return backend;
    }

    /// <summary>Creates the backend of one agent; tests substitute it.</summary>
    protected virtual OpenAiBackend CreateBackend(AgentBackendContext context) => new(this, context);

    /// <summary>The endpoint of <paramref name="endpoint"/>: <see cref="DefaultEndpoint"/> when empty, null when invalid.</summary>
    internal static Uri? ParseEndpoint(string? endpoint)
    {
        if (string.IsNullOrWhiteSpace(endpoint))
        {
            return DefaultEndpointUri;
        }

        return Uri.TryCreate(endpoint.Trim(), UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
            ? uri
            : null;
    }
}
