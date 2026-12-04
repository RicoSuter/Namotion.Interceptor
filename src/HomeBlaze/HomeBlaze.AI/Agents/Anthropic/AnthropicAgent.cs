using System.ComponentModel;
using Anthropic;
using Anthropic.Core;
using Anthropic.Exceptions;
using HomeBlaze.Abstractions.Attributes;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Mcp;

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
    // Only read and written while the base class holds the turn gate.
    private string _turnApiKey = string.Empty;
    private IChatClient? _chatClient;
    private string? _chatClientApiKey;

    public AnthropicAgent(AgentServices services, ILogger<AnthropicAgent> logger)
        : base(services, logger, AgentBackendTool.WebTools)
    {
    }

    /// <summary>The Anthropic API key.</summary>
    [Configuration(IsSecret = true)]
    public partial string? ApiKey { get; set; }

    /// <summary>The HTTP client that sends the API requests; it is not disposed by the agent.</summary>
    protected virtual HttpClient HttpClient => SharedHttpClient;

    protected override string ProviderName => "Anthropic";

    /// <summary>
    /// Creates the chat client for an API key. The agent reuses it while the key stays the same and never disposes it.
    /// Every request sets its model and output token limit in its options.
    /// </summary>
    /// <param name="apiKey">The API key, never empty.</param>
    protected virtual IChatClient CreateChatClient(string apiKey) =>
        // Options rather than an initializer: the parameterless constructor first resolves credentials, and a local
        // Anthropic profile would set the base URL that then receives the key. AuthToken is null, as the options would
        // otherwise read ANTHROPIC_AUTH_TOKEN and send it as Authorization. ANTHROPIC_BASE_URL and
        // ANTHROPIC_CUSTOM_HEADERS of the process environment still apply; the operator sets them. Disposing the
        // client would dispose the shared HttpClient.
        new AnthropicClient(new ClientOptions { ApiKey = apiKey, AuthToken = null, HttpClient = HttpClient }).AsIChatClient();

    protected override void ReadProviderConfiguration()
    {
        var apiKey = ApiKey;
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new AgentTurnException(AgentFailureKind.Configuration, "Set the API key of the agent.");
        }

        _turnApiKey = apiKey;
    }

    protected override IChatClient GetChatClient(string model)
    {
        if (_chatClient is null || _chatClientApiKey != _turnApiKey)
        {
            _chatClient = CreateChatClient(_turnApiKey);
            _chatClientApiKey = _turnApiKey;
        }

        return _chatClient;
    }

    protected override ChatOptions CreateChatOptions(string model, int maxOutputTokens, AgentEffort? effort, IReadOnlyList<McpToolInfo> tools) =>
        AnthropicChatOptions.Create(model, maxOutputTokens, effort, tools);

    protected override IChatClient WrapChatClient(IChatClient innerClient, AgentTurnRequest request) =>
        request.BackendTools.Count > 0
            ? new AnthropicServerToolClient(innerClient, request.Tools, request.BackendTools, MaxToolCallsPerTurn)
            : innerClient;

    protected override AgentTurnException? ClassifyException(Exception exception) => exception switch
    {
        AnthropicApiException api => ClassifyApiException(api),
        AnthropicSseException or AnthropicInvalidDataException => Failure(
            AgentFailureKind.Transient, "The Anthropic API failed while answering: " + DescribeEmbeddedError(exception.Message), exception),
        AnthropicException or HttpRequestException => Failure(
            AgentFailureKind.Transient, "The Anthropic API could not be reached: " + exception.Message, exception),
        _ => null
    };

    protected override string Redact(string message) => RedactSecret(message, _turnApiKey);

    private AgentTurnException ClassifyApiException(AnthropicApiException exception)
    {
        return exception switch
        {
            AnthropicUnauthorizedException => Failure(AgentFailureKind.Configuration, "The Anthropic API rejected the API key.", exception),
            AnthropicForbiddenException => Failure(
                AgentFailureKind.Configuration, "The API key may not use this model or feature: " + Describe(exception), exception),
            AnthropicNotFoundException => Failure(
                AgentFailureKind.Configuration, "The Anthropic API did not find the model: " + Describe(exception), exception),
            AnthropicRateLimitException => Failure(
                AgentFailureKind.UsageLimit, "The Anthropic API rate limit is reached: " + Describe(exception), exception),
            // Transient: background runs do not use the chat history, and a chat recovers with a new conversation.
            AnthropicBadRequestException when IsPromptTooLong(exception) => Failure(
                AgentFailureKind.Transient,
                "The request is too long for the model: " + Describe(exception) + ". In the chat, start a new conversation.",
                exception),
            _ => Failure(AgentFailureKind.Transient, "The Anthropic API failed: " + Describe(exception), exception)
        };
    }

    private static bool IsPromptTooLong(AnthropicApiException exception) =>
        ApiErrorBody.TryGetMessage(exception.ResponseBody) is { } message &&
        message.Contains("prompt is too long", StringComparison.OrdinalIgnoreCase);

    private static string Describe(AnthropicApiException exception)
    {
        var status = (int)exception.StatusCode;
        return ApiErrorBody.TryGetMessage(exception.ResponseBody) is { } message ? $"{message} ({status})" : $"status code {status}";
    }

    // A stream error carries the API's error object inside its message, for example an overloaded error mid-answer.
    private static string DescribeEmbeddedError(string message)
    {
        var start = message.IndexOf('{');
        var end = message.LastIndexOf('}');
        return start >= 0 && end > start && ApiErrorBody.TryGetMessage(message[start..(end + 1)]) is { } errorMessage
            ? errorMessage
            : message;
    }
}
