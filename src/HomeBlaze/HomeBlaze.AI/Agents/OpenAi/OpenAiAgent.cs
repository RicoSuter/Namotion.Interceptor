using System.ClientModel;
using System.ClientModel.Primitives;
using System.ComponentModel;
using HomeBlaze.Abstractions.Attributes;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Mcp;
using OpenAI;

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

    // Sent when no key is set: the SDK requires a credential, and servers that need none ignore it.
    private const string PlaceholderApiKey = "no-key";

    // Bounds the clients of models that were configured once and are no longer used.
    private const int MaxCachedChatClients = 4;

    private static readonly Uri DefaultEndpointUri = new(DefaultEndpoint);

    // Only read and written while the base class holds the turn gate. One client per API and model, so chat and
    // background turns with different models keep theirs; cleared when the endpoint or key changes, or when full.
    private readonly Dictionary<(OpenAiApi Api, string Model), IChatClient> _chatClients = [];
    private TurnSettings _turnSettings = new(DefaultEndpointUri, null, OpenAiApi.ChatCompletions);
    private (Uri Endpoint, string? ApiKey)? _chatClientsConnection;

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

    /// <summary>The HTTP client that sends the API requests; it is not disposed by the agent.</summary>
    protected virtual HttpClient HttpClient => SharedHttpClient;

    protected override string ProviderName => "OpenAI-compatible";

    /// <summary>Returns whether <paramref name="endpoint"/> is empty or an absolute <c>http</c> or <c>https</c> URL.</summary>
    public static bool IsValidEndpoint(string? endpoint) => ParseEndpoint(endpoint) is not null;

    /// <summary>Creates the options of a new client; the caller sets the endpoint.</summary>
    protected virtual OpenAIClientOptions CreateClientOptions() => new()
    {
        Transport = new HttpClientPipelineTransport(HttpClient),
        // Between bytes of a response: a local server can take minutes to load a model before its first byte.
        NetworkTimeout = TimeSpan.FromMinutes(10)
    };

    /// <summary>
    /// Creates the chat client for the settings of a turn. The agent reuses it while the settings and the model stay
    /// the same and never disposes it.
    /// </summary>
    /// <param name="endpoint">The endpoint.</param>
    /// <param name="apiKey">The API key, never empty.</param>
    /// <param name="api">The API.</param>
    /// <param name="model">The model; a Chat Completions client is bound to it.</param>
    protected virtual IChatClient CreateChatClient(Uri endpoint, string apiKey, OpenAiApi api, string model)
    {
        var options = CreateClientOptions();
        options.Endpoint = endpoint;
        var client = new OpenAIClient(new ApiKeyCredential(apiKey), options);
        return api == OpenAiApi.Responses
            ? OpenAiResponses.CreateChatClient(client, model)
            : client.GetChatClient(model).AsIChatClient();
    }

    protected override void ReadProviderConfiguration()
    {
        // The edit form clears the key before it writes a new endpoint and writes the new key last. Reading the endpoint
        // before and after the key, until both reads agree, pairs a key with the wrong endpoint only if two saves happen
        // during a single read.
        string? endpointText;
        string? apiKey;
        do
        {
            endpointText = Endpoint;
            apiKey = ApiKey;
        }
        while (!string.Equals(endpointText, Endpoint, StringComparison.Ordinal));

        var endpoint = ParseEndpoint(endpointText) ?? throw new AgentTurnException(
            AgentFailureKind.Configuration, "Set the endpoint of the agent to an http or https URL, or leave it empty for OpenAI.");
        _turnSettings = new TurnSettings(endpoint, string.IsNullOrWhiteSpace(apiKey) ? null : apiKey.Trim(), Api);
    }

    protected override IChatClient GetChatClient(string model)
    {
        var connection = (_turnSettings.Endpoint, _turnSettings.ApiKey);
        if (_chatClientsConnection != connection)
        {
            _chatClients.Clear();
            _chatClientsConnection = connection;
        }

        var key = (_turnSettings.Api, model);
        if (!_chatClients.TryGetValue(key, out var client))
        {
            if (_chatClients.Count >= MaxCachedChatClients)
            {
                _chatClients.Clear();
            }

            client = CreateChatClient(_turnSettings.Endpoint, _turnSettings.ApiKey ?? PlaceholderApiKey, _turnSettings.Api, model);
            _chatClients[key] = client;
        }

        return client;
    }

    protected override ChatOptions CreateChatOptions(string model, int maxOutputTokens, AgentEffort? effort, IReadOnlyList<McpToolInfo> tools) =>
        OpenAiChatOptions.Create(_turnSettings.Api, model, maxOutputTokens, effort, tools);

    protected override ChatOptions CreateSummaryOptions(string model, int maxOutputTokens) =>
        OpenAiChatOptions.CreateSummary(_turnSettings.Api, model, maxOutputTokens);

    protected override AgentTurnException? ClassifyException(Exception exception)
    {
        // Once its retries are exhausted, the SDK throws the exceptions of all attempts; the last one decides.
        var failure = exception is AggregateException { InnerExceptions.Count: > 0 } aggregate ? aggregate.InnerExceptions[^1] : exception;
        return failure switch
        {
            ClientResultException { Status: 0 } unreachable => Failure(
                AgentFailureKind.Transient,
                $"The endpoint {_turnSettings.Endpoint} could not be reached: {(unreachable.InnerException ?? unreachable).Message}",
                failure),
            ClientResultException result => ClassifyStatus(result),
            IOException => Failure(AgentFailureKind.Transient, "The endpoint failed while answering: " + failure.Message, failure),
            // The base class handles a cancelled turn; this is the network timeout of an attempt.
            OperationCanceledException or TimeoutException => Failure(
                AgentFailureKind.Transient, $"The {ProviderName} API did not answer in time.", failure),
            _ => null
        };
    }

    protected override string Redact(string message) => RedactSecret(message, _turnSettings.ApiKey);

    private AgentTurnException ClassifyStatus(ClientResultException exception)
    {
        var body = TryReadBody(exception);
        var message = ApiErrorBody.TryGetMessage(body);
        var description = message is null ? $"status code {exception.Status}" : $"{message} ({exception.Status})";
        return exception.Status switch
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
            _ => Failure(AgentFailureKind.Transient, "The endpoint failed: " + description, exception)
        };
    }

    private AgentTurnException ClassifyBadRequest(ClientResultException exception, string? body, string? message, string description)
    {
        if (_turnSettings.Api == OpenAiApi.Responses && ContainsIgnoringCase(message, "Model not supported"))
        {
            return Failure(
                AgentFailureKind.Configuration,
                $"The deployment does not support the Responses API: {description}. Set the API of the agent to Chat Completions.",
                exception);
        }

        // Configuration: the same request fails again until the model or the effort changes.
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

        return Failure(AgentFailureKind.Transient, "The endpoint failed: " + description, exception);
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

    private static Uri? ParseEndpoint(string? endpoint)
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

    private readonly record struct TurnSettings(Uri Endpoint, string? ApiKey, OpenAiApi Api);
}
