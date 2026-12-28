using System.ClientModel;
using System.ClientModel.Primitives;
using HomeBlaze.AI.Agents;
using Microsoft.Extensions.AI;
using Namotion.Interceptor.Mcp;
using OpenAI;

namespace HomeBlaze.AI.OpenAi;

/// <summary>
/// The session of one agent with an OpenAI-compatible API; it reads its settings from the provider at each turn.
/// </summary>
internal class OpenAiBackend : ChatClientBackend
{
    // Sent when no key is set: the SDK requires a credential, and servers that need none ignore it.
    private const string PlaceholderApiKey = "no-key";

    // Bounds the clients of models that were configured once and are no longer used.
    private const int MaxCachedChatClients = 4;

    private readonly OpenAiProvider _provider;

    // The agent calls the members of a backend under its turn gate, never concurrently. One client per model, so chat
    // and background turns with different models keep theirs; cleared when the turn settings change, or when full.
    private readonly Dictionary<string, IChatClient> _chatClients = [];
    private TurnSettings _turnSettings = new(OpenAiProvider.DefaultEndpointUri, null, OpenAiApi.ChatCompletions);
    private TurnSettings? _chatClientsSettings;

    public OpenAiBackend(OpenAiProvider provider, AgentBackendContext context)
        : base(context)
    {
        _provider = provider;
    }

    /// <summary>The HTTP client that sends the API requests; it is not disposed by the backend.</summary>
    internal virtual HttpClient HttpClient => SharedHttpClient;

    protected override string ProviderName => "OpenAI-compatible";

    /// <summary>Creates the options of a new client; the caller sets the endpoint.</summary>
    internal virtual OpenAIClientOptions CreateClientOptions() => new()
    {
        Transport = new HttpClientPipelineTransport(HttpClient),
        // Between bytes of a response: a local server can take minutes to load a model before its first byte.
        NetworkTimeout = TimeSpan.FromMinutes(10)
    };

    /// <summary>
    /// Creates the chat client for the settings of a turn. The backend reuses it while the settings and the model
    /// stay the same and never disposes it.
    /// </summary>
    /// <param name="endpoint">The endpoint.</param>
    /// <param name="apiKey">The API key, never empty.</param>
    /// <param name="api">The API.</param>
    /// <param name="model">The model; a Chat Completions client is bound to it.</param>
    internal virtual IChatClient CreateChatClient(Uri endpoint, string apiKey, OpenAiApi api, string model)
    {
        var options = CreateClientOptions();
        options.Endpoint = endpoint;
        var client = new OpenAIClient(new ApiKeyCredential(apiKey), options);
        return api == OpenAiApi.Responses
            ? OpenAiResponses.CreateChatClient(client, model)
            : client.GetChatClient(model).AsIChatClient();
    }

    protected override ChatClientTurnSettings ReadProviderConfiguration()
    {
        // The provider edit form clears the key before it writes a new endpoint and writes the new key last. Reading the endpoint
        // before and after the key, until both reads agree, pairs a key with the wrong endpoint only if two saves happen
        // during a single read.
        string? endpointText;
        string? apiKey;
        do
        {
            endpointText = _provider.Endpoint;
            apiKey = _provider.ApiKey;
        }
        while (!string.Equals(endpointText, _provider.Endpoint, StringComparison.Ordinal));

        var endpoint = OpenAiProvider.ParseEndpoint(endpointText) ?? throw new AgentTurnException(
            AgentFailureKind.Configuration, "Set the endpoint of the provider to an http or https URL without credentials, query or fragment, or leave it empty for OpenAI.");
        _turnSettings = new TurnSettings(endpoint, string.IsNullOrWhiteSpace(apiKey) ? null : apiKey.Trim(), _provider.Api);
        return new ChatClientTurnSettings(_provider.Model, _provider.MaxTokens, _provider.HistoryTokenBudget);
    }

    protected override IChatClient GetChatClient(string model)
    {
        if (_chatClientsSettings != _turnSettings)
        {
            _chatClients.Clear();
            _chatClientsSettings = _turnSettings;
        }

        if (!_chatClients.TryGetValue(model, out var client))
        {
            if (_chatClients.Count >= MaxCachedChatClients)
            {
                _chatClients.Clear();
            }

            client = CreateChatClient(_turnSettings.Endpoint, _turnSettings.ApiKey ?? PlaceholderApiKey, _turnSettings.Api, model);
            _chatClients[model] = client;
        }

        return client;
    }

    protected override ChatOptions CreateChatOptions(string model, int maxOutputTokens, AgentEffort? effort, IReadOnlyList<McpToolInfo> tools) =>
        OpenAiChatOptions.Create(_turnSettings.Api, model, maxOutputTokens, effort, tools);

    protected override ChatOptions CreateSummaryOptions(string model, int maxOutputTokens, AgentEffort? effort) =>
        OpenAiChatOptions.CreateSummary(_turnSettings.Api, model, maxOutputTokens, effort);

    protected override AgentTurnException? ClassifyException(Exception exception) => exception switch
    {
        ClientResultException { Status: 0 } unreachable => Failure(
            AgentFailureKind.Transient,
            $"The endpoint {_turnSettings.Endpoint} could not be reached: {(unreachable.InnerException ?? unreachable).Message}",
            exception),
        ClientResultException result => ClassifyStatus(result),
        IOException => Failure(AgentFailureKind.Transient, "The endpoint failed while answering: " + exception.Message, exception),
        // A timeout reported as such rather than as a cancellation.
        TimeoutException => Failure(AgentFailureKind.Transient, $"The {ProviderName} API did not answer in time.", exception),
        _ => null
    };

    protected override string Redact(string message) => RedactSecret(message, _turnSettings.ApiKey);

    protected override void RecordUsage(AgentUsage? usage) => _provider.RecordUsage(usage);

    private AgentTurnException ClassifyStatus(ClientResultException exception)
    {
        var body = TryReadBody(exception);
        var message = ApiErrorBody.TryGetMessage(body);
        var description = message is null ? $"status code {exception.Status}" : $"{message} ({exception.Status})";
        var failure = exception.Status switch
        {
            400 => ClassifyBadRequest(exception, body, message, description),
            401 when _turnSettings.ApiKey is null => Failure(AgentFailureKind.Configuration, "The endpoint requires an API key.", exception),
            401 => Failure(AgentFailureKind.Configuration, "The endpoint rejected the API key.", exception),
            403 => Failure(AgentFailureKind.Configuration, "The API key may not use this model or feature: " + description, exception),
            404 => Failure(
                AgentFailureKind.Configuration,
                $"The endpoint did not find the model or deployment: {description}. Check the model and the endpoint path.",
                exception),
            429 => Failure(AgentFailureKind.UsageLimit, "The rate limit or quota of the endpoint is reached: " + description, exception),
            _ => null
        };
        return failure ?? Failure(AgentFailureKind.Transient, "The endpoint failed: " + description, exception);
    }

    private AgentTurnException? ClassifyBadRequest(ClientResultException exception, string? body, string? message, string description)
    {
        if (_turnSettings.Api == OpenAiApi.Responses && ContainsIgnoringCase(message, "Model not supported"))
        {
            return Failure(
                AgentFailureKind.Configuration,
                $"The deployment does not support the Responses API: {description}. Set the API of the provider to Chat Completions.",
                exception);
        }

        // Configuration: the same request fails again until the model or the effort changes.
        if (_turnSettings.Api == OpenAiApi.Responses && ContainsIgnoringCase(message, "encrypted content") && ContainsIgnoringCase(message, "not supported"))
        {
            return Failure(
                AgentFailureKind.Configuration,
                $"The model does not support the Responses API options of the agent: {description}. Set the API of the provider to Chat Completions.",
                exception);
        }

        if (ContainsIgnoringCase(message, "does not support tools"))
        {
            return Failure(
                AgentFailureKind.Configuration,
                $"The model does not support tool calls: {description}. Choose a model that supports tools.",
                exception);
        }

        if (IsUnsupportedEffort(message))
        {
            return Failure(
                AgentFailureKind.Configuration,
                $"The model does not support the effort setting: {description}. Set the effort of the agent to Default.",
                exception);
        }

        // Transient: background runs do not use the chat history, and a chat recovers with a new conversation.
        if (IsContextLengthExceeded(body, message))
        {
            return Failure(
                AgentFailureKind.Transient,
                $"The request is too long for the model: {description}. In the chat, start a new conversation.",
                exception);
        }

        return null;
    }

    // Chat Completions names the parameter reasoning_effort, Responses reasoning.effort.
    private static bool IsUnsupportedEffort(string? message) =>
        ContainsIgnoringCase(message, "reasoning_effort") || ContainsIgnoringCase(message, "reasoning.effort");

    // OpenAI sends the code; Ollama only says so in the message, as "context length" or, from its llama.cpp runner,
    // "context size".
    private static bool IsContextLengthExceeded(string? body, string? message) =>
        ApiErrorBody.TryGetCode(body) == "context_length_exceeded" ||
        ContainsIgnoringCase(message, "context length") ||
        ContainsIgnoringCase(message, "context size");

    private static bool ContainsIgnoringCase(string? message, string value) =>
        message?.Contains(value, StringComparison.OrdinalIgnoreCase) == true;

    private static string? TryReadBody(ClientResultException exception)
    {
        try
        {
            return exception.GetRawResponse()?.Content?.ToString();
        }
        catch (InvalidOperationException)
        {
            // The body was not buffered; the failure is described by its status code.
            return null;
        }
    }

    private readonly record struct TurnSettings(Uri Endpoint, string? ApiKey, OpenAiApi Api);
}
