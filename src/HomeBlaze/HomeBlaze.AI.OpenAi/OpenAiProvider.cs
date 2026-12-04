using System.ComponentModel;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.AI.Agents;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.AI.OpenAi;

/// <summary>
/// A connection to an OpenAI-compatible API, such as OpenAI, Azure AI Foundry or a local server.
/// </summary>
[Category("AI")]
[Description("LLM provider for an OpenAI-compatible API: OpenAI, Azure AI Foundry or a local server such as Ollama.")]
[InterceptorSubject]
public partial class OpenAiProvider : IConfigurable, ITitleProvider, IIconProvider, ILlmProvider
{
    /// <summary>The endpoint used when <see cref="Endpoint"/> is empty.</summary>
    public const string DefaultEndpoint = "https://api.openai.com/v1";

    /// <summary>The URI of <see cref="DefaultEndpoint"/>.</summary>
    internal static readonly Uri DefaultEndpointUri = new(DefaultEndpoint);

    private readonly LlmProviderActivity _activity;

    public OpenAiProvider()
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

    /// <summary>
    /// The base URL of the API, for example <c>https://my-resource.openai.azure.com/openai/v1/</c> or
    /// <c>http://localhost:11434/v1</c>; empty for <see cref="DefaultEndpoint"/>.
    /// </summary>
    [Configuration]
    public partial string? Endpoint { get; set; }

    /// <summary>The API key; empty for a server that needs none.</summary>
    [Configuration(IsSecret = true)]
    public partial string? ApiKey { get; set; }

    /// <summary>The API its backends call.</summary>
    [Configuration]
    [State("API", IsDiscrete = true, Position = 2)]
    public partial OpenAiApi Api { get; set; }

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
    public string? Title => Name ?? "OpenAI";

    public string? IconName => "Hub";

    /// <inheritdoc />
    public string SessionKind => "chat-history";

    /// <inheritdoc />
    public IReadOnlyList<AgentBackendTool> SupportedBackendTools => [];

    /// <inheritdoc />
    public bool RequiresModel => true;

    /// <inheritdoc />
    public event Action? ConfigurationChanged
    {
        add => _activity.AddConfigurationChangedHandler(value);
        remove => _activity.RemoveConfigurationChangedHandler(value);
    }

    /// <summary>
    /// Returns whether <paramref name="endpoint"/> is empty or an absolute <c>http</c> or <c>https</c> URL without user
    /// info, query and fragment, which could carry credentials into requests, logs and status messages.
    /// </summary>
    public static bool IsValidEndpoint(string? endpoint) => ParseEndpoint(endpoint) is not null;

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
    internal virtual OpenAiBackend CreateBackend(AgentBackendContext context) => new(this, context);

    /// <summary>
    /// The endpoint of <paramref name="endpoint"/>: <see cref="DefaultEndpoint"/> when empty, null when invalid, see
    /// <see cref="IsValidEndpoint"/>.
    /// </summary>
    internal static Uri? ParseEndpoint(string? endpoint)
    {
        if (string.IsNullOrWhiteSpace(endpoint))
        {
            return DefaultEndpointUri;
        }

        if (!Uri.TryCreate(endpoint.Trim(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            return null;
        }

        return uri.UserInfo.Length == 0 && uri.Query.Length == 0 && uri.Fragment.Length == 0 ? uri : null;
    }
}
