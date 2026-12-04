using System.Net;
using System.Text;
using System.Text.Json;
using HomeBlaze.Abstractions.Attributes;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Mcp;

namespace HomeBlaze.AI.Agents;

/// <summary>
/// Base of the agents that run the tool loop in-process on a Microsoft.Extensions.AI chat client. It keeps the chat
/// history itself and summarizes the older part with one extra model call when a chat request exceeds
/// <see cref="HistoryTokenBudget"/> input tokens.
/// </summary>
[InterceptorSubject]
[System.Diagnostics.CodeAnalysis.SuppressMessage("SonarAnalyzer", "S1200", Justification = "The in-process turn adapts between Microsoft.Extensions.AI, the history, the compaction policy and the agent types; that coupling is the base's purpose, and provider specifics live in the subclasses.")]
public abstract partial class ChatClientAgentBase : LlmAgentBase
{
    private const int SummaryMaxOutputTokens = 4096;

    private readonly ILogger _logger;

    // Only read and written while the base class holds the turn gate.
    private ChatHistory _history = new();
    private CompactionBrake _compactionBrake;
    private long _compactionFloor;
    private PendingCompaction? _pendingCompaction;
    private AgentUsage? _unreportedUsage;

    protected ChatClientAgentBase(AgentServices services, ILogger logger, IReadOnlyList<AgentBackendTool>? supportedBackendTools = null)
        : base(services, logger, supportedBackendTools)
    {
        _logger = logger;
        MaxTokens = 16000;
        HistoryTokenBudget = 100_000;
    }

    /// <summary>Output token limit per model request, including thinking tokens.</summary>
    [Configuration]
    public partial int MaxTokens { get; set; }

    /// <summary>
    /// Input tokens of a chat request above which older chat messages are summarized; zero or less never summarizes.
    /// </summary>
    [Configuration]
    public partial int HistoryTokenBudget { get; set; }

    /// <summary>
    /// The HTTP client of every API agent and turn, one connection pool; keys travel per request, not per client. Its
    /// timeout is infinite because the SDKs apply their own, which the default of 100 seconds would otherwise cut short.
    /// It is never disposed.
    /// </summary>
    protected static HttpClient SharedHttpClient { get; } = new(new SocketsHttpHandler
    {
        AutomaticDecompression = DecompressionMethods.All,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    })
    {
        Timeout = Timeout.InfiniteTimeSpan
    };

    /// <summary>The provider in failure messages, for example <c>Anthropic</c> in "The Anthropic API did not answer in time."</summary>
    protected abstract string ProviderName { get; }

    /// <summary>
    /// Reads and validates the provider settings at the start of each turn. The other hooks of that turn use the values
    /// it read, so a change during the turn applies to the next one.
    /// </summary>
    /// <exception cref="AgentTurnException">A setting is missing or invalid, with kind <see cref="AgentFailureKind.Configuration"/>.</exception>
    protected abstract void ReadProviderConfiguration();

    /// <summary>
    /// Returns the inner chat client for the settings read by <see cref="ReadProviderConfiguration"/> and the model.
    /// The base class never disposes it.
    /// </summary>
    protected abstract IChatClient GetChatClient(string model);

    /// <summary>Creates the options of the model requests of a turn.</summary>
    protected abstract ChatOptions CreateChatOptions(string model, int maxOutputTokens, AgentEffort? effort, IReadOnlyList<McpToolInfo> tools);

    /// <summary>
    /// Creates the options of the request that summarizes the chat history; the default always asks for low reasoning
    /// effort. <paramref name="effort"/> is the effort of the turn that triggered the compaction, null when it had none.
    /// </summary>
    protected virtual ChatOptions CreateSummaryOptions(string model, int maxOutputTokens, AgentEffort? effort) => new()
    {
        ModelId = model,
        MaxOutputTokens = maxOutputTokens,
        // Low effort rather than no thinking, which some models reject.
        Reasoning = new ReasoningOptions { Effort = ReasoningEffort.Low }
    };

    /// <summary>Wraps the inner client for one turn; the default returns it unchanged. The wrapper is not disposed.</summary>
    protected virtual IChatClient WrapChatClient(IChatClient innerClient, AgentTurnRequest request) => innerClient;

    /// <summary>
    /// Maps a provider exception to a turn failure created with <see cref="Failure"/>, or returns null for an exception
    /// the provider does not know, which the base class logs and reports as transient. It is never called with an
    /// <see cref="OperationCanceledException"/>, and of an <see cref="AggregateException"/> it gets the last inner exception.
    /// </summary>
    protected abstract AgentTurnException? ClassifyException(Exception exception);

    /// <summary>Removes the secrets of the current turn, such as the API key, from a message.</summary>
    protected abstract string Redact(string message);

    /// <summary>Creates a turn failure whose message has passed through <see cref="Redact"/>.</summary>
    protected AgentTurnException Failure(AgentFailureKind kind, string message, Exception exception) =>
        new(kind, Redact(message), innerException: exception);

    /// <summary>Replaces each occurrence of <paramref name="secret"/> in <paramref name="message"/> with a marker.</summary>
    // The SDKs do not put keys into exception messages; this guards against a response that echoes one.
    protected static string RedactSecret(string message, string? secret) =>
        string.IsNullOrEmpty(secret) ? message : message.Replace(secret, "[redacted]", StringComparison.Ordinal);

    protected sealed override async Task OnStartingAsync(CancellationToken cancellationToken)
    {
        ResetCompactionState();
        _history = await ReadSessionAsync(ChatHistory.Deserialize, cancellationToken) ?? new ChatHistory();
    }

    protected sealed override async Task ResetSessionAsync(CancellationToken cancellationToken)
    {
        _history = new ChatHistory();
        ResetCompactionState();
        await WriteSessionAsync(null, cancellationToken);
    }

    protected sealed override async Task<AgentTurnResult> ExecuteTurnAsync(
        AgentTurnRequest request, IProgress<AgentTurnUpdate> progress, CancellationToken cancellationToken)
    {
        // Set again only by a chat turn that succeeds, so a later turn never compacts with stale token counts.
        _pendingCompaction = null;
        var (model, maxTokens) = GetValidatedConfiguration(request);
        var isChat = request.Kind == AgentTurnKind.Chat;
        var messages = isChat
            ? _history.BuildRequestMessages(request.SystemPrompt, request.UserMessage)
            : [new ChatMessage(ChatRole.System, request.SystemPrompt), new ChatMessage(ChatRole.User, request.UserMessage)];
        var options = CreateChatOptions(model, maxTokens, request.Effort, request.Tools.Tools);

        var updates = new List<ChatResponseUpdate>();
        var answer = new AgentAnswerText();
        long? firstRequestInputTokens = null;
        long lastRequestInputTokens = 0;
        IChatClient innerClient;
        try
        {
            innerClient = GetChatClient(model);

            // The tool set's budget governs: over it, calls get an error result. The client's own limits only stop a
            // model that ignores those errors, because its last iteration drops the tools, and a request whose tools
            // change mid-turn invalidates the reasoning the API expects back. Neither client is disposed: that would
            // dispose the reused inner client.
            var iterationLimit = GetModelRoundLimit();
            var client = new FunctionInvokingChatClient(WrapChatClient(innerClient, request))
            {
                MaximumIterationsPerRequest = iterationLimit,
                MaximumConsecutiveErrorsPerRequest = iterationLimit
            };

            await foreach (var update in client.GetStreamingResponseAsync(messages, options, cancellationToken))
            {
                updates.Add(update);
                TrackRequestInputTokens(update, ref firstRequestInputTokens, ref lastRequestInputTokens);
                AppendAnswerText(answer, update, progress);
            }
        }
        catch (AggregateException exception) when (IsWrappedCancellation(exception, cancellationToken))
        {
            // A retry policy that collected an earlier failure wraps the cancellation; the base class only treats an
            // OperationCanceledException of a cancelled turn as a cancellation.
            throw new OperationCanceledException("The turn was cancelled.", exception, cancellationToken);
        }
        catch (Exception exception) when (Classify(exception, cancellationToken) is { } failure)
        {
            throw failure;
        }

        var response = updates.ToChatResponse();

        // Text written before a tool call is streamed but is not the answer, which must start with the quiet marker of
        // a background run, for example.
        var finalText = answer.FinalSegment;
        if (string.IsNullOrWhiteSpace(finalText))
        {
            ThrowIfNotAnswered(response.FinishReason, maxTokens);
        }

        if (isChat)
        {
            _history.Append(new ChatMessage(ChatRole.User, request.UserMessage), response.Messages);
            await SaveHistoryAsync();
            _pendingCompaction = new PendingCompaction(innerClient, model, maxTokens, firstRequestInputTokens ?? 0, lastRequestInputTokens, request.Effort);
        }

        // A summary runs after its turn is recorded, so its usage is reported with the next turn.
        var usage = Add(ToAgentUsage(response.Usage), _unreportedUsage);
        _unreportedUsage = null;
        return new AgentTurnResult(answer.Text ?? string.Empty, usage, RateLimit: null) { FinalText = finalText };
    }

    protected sealed override async Task OnChatTurnCompletedAsync(CancellationToken cancellationToken)
    {
        if (_pendingCompaction is { } pending)
        {
            _pendingCompaction = null;
            await CompactHistoryIfNeededAsync(pending, cancellationToken);
        }
    }

    private (string Model, int MaxTokens) GetValidatedConfiguration(AgentTurnRequest request)
    {
        ReadProviderConfiguration();

        var model = request.Model;
        if (string.IsNullOrWhiteSpace(model))
        {
            throw new AgentTurnException(AgentFailureKind.Configuration, "Set the model of the agent.");
        }

        var maxTokens = MaxTokens;
        if (maxTokens <= 0)
        {
            throw new AgentTurnException(AgentFailureKind.Configuration, "Set the output token limit of the agent to a positive number.");
        }

        return (model, maxTokens);
    }

    private static bool IsWrappedCancellation(AggregateException exception, CancellationToken cancellationToken) =>
        cancellationToken.IsCancellationRequested && exception.InnerExceptions.Any(inner => inner is OperationCanceledException);

    private AgentTurnException? Classify(Exception exception, CancellationToken cancellationToken)
    {
        if (exception is AgentTurnException || (exception is OperationCanceledException && cancellationToken.IsCancellationRequested))
        {
            return null;
        }

        // Once its retries are exhausted, an SDK throws the exceptions of all attempts; the last one decides.
        var lastException = exception is AggregateException { InnerExceptions.Count: > 0 } aggregate ? aggregate.InnerExceptions[^1] : exception;
        if (lastException is OperationCanceledException)
        {
            return Failure(AgentFailureKind.Transient, $"The {ProviderName} API did not answer in time.", lastException);
        }

        if (ClassifyException(lastException) is { } failure)
        {
            return failure;
        }

        LogUnexpectedFailure(exception);

        // Redacted like the others: the base class would show and log the message as it is.
        return Failure(AgentFailureKind.Transient, $"The {ProviderName} client failed: " + exception.Message, exception);
    }

    // Text after a tool call or tool result, of a graph tool or a server tool, starts a new segment of the answer.
    private static void AppendAnswerText(AgentAnswerText answer, ChatResponseUpdate update, IProgress<AgentTurnUpdate> progress)
    {
        foreach (var content in update.Contents)
        {
            if (content is ToolCallContent or ToolResultContent)
            {
                answer.StartSegment();
            }
            else if (content is TextContent text)
            {
                answer.Append(text.Text, progress);
            }
        }
    }

    private static void TrackRequestInputTokens(ChatResponseUpdate update, ref long? firstRequestInputTokens, ref long lastRequestInputTokens)
    {
        foreach (var content in update.Contents)
        {
            // One usage per model request: the first shows the context this turn started from, the last the
            // context the next turn starts from. Their sum, as in the response usage, says neither.
            if (content is UsageContent usageContent)
            {
                lastRequestInputTokens = usageContent.Details.InputTokenCount ?? 0;
                firstRequestInputTokens ??= lastRequestInputTokens;
            }
        }
    }

    private static void ThrowIfNotAnswered(ChatFinishReason? finishReason, int maxTokens)
    {
        if (finishReason == ChatFinishReason.ContentFilter)
        {
            throw new AgentTurnException(AgentFailureKind.Transient, "The model declined to answer.");
        }

        if (finishReason == ChatFinishReason.Length)
        {
            throw new AgentTurnException(
                AgentFailureKind.Transient, $"The model reached the output token limit of {maxTokens} tokens before answering.");
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("SonarAnalyzer", "S6667", Justification = "The cancellation is an expected stop, and the failure is logged with its redacted message only because the exception text can echo the API key.")]
    private async Task CompactHistoryIfNeededAsync(PendingCompaction pending, CancellationToken cancellationToken)
    {
        var (client, model, maxTokens, firstRequestInputTokens, lastRequestInputTokens, effort) = pending;
        long budget = HistoryTokenBudget;
        if (budget <= 0)
        {
            return;
        }

        if (_compactionBrake == CompactionBrake.Measuring)
        {
            // The first request after a compaction shows what it achieved. When it stayed over the budget, for example
            // because the system prompt and tools alone exceed it, summarizing again only pays off after real growth or
            // once much of the history can be summarized, such as a large exchange the compaction had to keep.
            (_compactionBrake, _compactionFloor) = firstRequestInputTokens > budget
                ? (CompactionBrake.MeasuredFloor, firstRequestInputTokens + budget / 2)
                : (CompactionBrake.None, 0);
        }

        if (lastRequestInputTokens <= budget)
        {
            return;
        }

        // Aims at half the budget, so that a few turns fit before the next compaction. The estimate below uses the same
        // share, so it counts what this compaction would summarize, not the most any split could.
        var keepFraction = Math.Clamp(budget / 2.0 / lastRequestInputTokens, 0, 0.5);
        if (IsHeldBackByCompactionFloor(lastRequestInputTokens, budget, keepFraction))
        {
            return;
        }

        ChatHistoryCompactionOutcome outcome;
        try
        {
            var compaction = await _history.CompactAsync(
                client,
                CreateSummaryOptions(model, Math.Min(maxTokens, SummaryMaxOutputTokens), effort),
                keepFraction,
                cancellationToken: cancellationToken);
            outcome = compaction.Outcome;
            _unreportedUsage = Add(_unreportedUsage, ToAgentUsage(compaction.Usage));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The answer is already in the timeline; the history is summarized after a later turn.
            _logger.LogInformation("Summarizing the chat history of agent {Agent} was cancelled.", Title);
            return;
        }
        catch (Exception exception)
        {
            // The turn already has its answer; the history stays as it was.
            _logger.LogWarning(
                "The chat history of agent {Agent} could not be summarized: {Message}",
                Title, Redact(exception.Message));
            outcome = ChatHistoryCompactionOutcome.SummaryIncomplete;
        }

        switch (outcome)
        {
            case ChatHistoryCompactionOutcome.Compacted:
                _compactionBrake = CompactionBrake.Measuring;
                await SaveHistoryAsync();
                break;
            case ChatHistoryCompactionOutcome.SummaryIncomplete:
                // A failing summary would otherwise cost a model call on every turn; retried after real growth.
                _compactionBrake = CompactionBrake.FailedSummaryFloor;
                _compactionFloor = lastRequestInputTokens + budget / 2;
                _logger.LogWarning("The chat history of agent {Agent} was not summarized; it is retried once the chat has grown.", Title);
                break;
        }
    }

    private bool IsHeldBackByCompactionFloor(long lastRequestInputTokens, long budget, double keepFraction) => _compactionBrake switch
    {
        // A measured floor gives way once much of the history can be summarized; a failed summary waits for growth.
        CompactionBrake.MeasuredFloor => lastRequestInputTokens <= _compactionFloor && _history.EstimateSummarizableTokens(keepFraction) < budget / 2,
        CompactionBrake.FailedSummaryFloor => lastRequestInputTokens <= _compactionFloor,
        _ => false
    };

    private void ResetCompactionState()
    {
        _compactionBrake = CompactionBrake.None;
        _compactionFloor = 0;
        _pendingCompaction = null;
    }

    private async Task SaveHistoryAsync()
    {
        string json;
        try
        {
            json = _history.Serialize();
        }
        catch (Exception exception) when (exception is NotSupportedException or JsonException or InvalidOperationException)
        {
            _logger.LogWarning(exception, "The chat history of agent {Agent} could not be serialized.", Title);
            return;
        }

        // Not cancellable: the answer is already in the history, so the file must follow it.
        await WriteSessionAsync(json, CancellationToken.None);
    }

    private static AgentUsage? ToAgentUsage(UsageDetails? details)
    {
        if (details is null)
        {
            return null;
        }

        // The input count of Microsoft.Extensions.AI includes cache reads and writes; AgentUsage counts them apart.
        var cacheRead = details.CachedInputTokenCount ?? 0;
        var cacheCreation = details.AdditionalCounts?.TryGetValue("CacheCreationInputTokens", out var count) == true ? count : 0;
        var input = Math.Max((details.InputTokenCount ?? 0) - cacheRead - cacheCreation, 0);
        return new AgentUsage(input, details.OutputTokenCount ?? 0, cacheRead, cacheCreation);
    }

    private static AgentUsage? Add(AgentUsage? first, AgentUsage? second)
    {
        if (first is null || second is null)
        {
            return first ?? second;
        }

        return new AgentUsage(
            first.InputTokens + second.InputTokens,
            first.OutputTokens + second.OutputTokens,
            first.CacheReadInputTokens + second.CacheReadInputTokens,
            first.CacheCreationInputTokens + second.CacheCreationInputTokens);
    }

    private void LogUnexpectedFailure(Exception exception)
    {
        // Without the exception object, whose messages a log sink would write as they are; stack traces hold no key.
        _logger.LogError(
            "The {Provider} client of agent {Agent} failed unexpectedly with {ExceptionType}: {Message}{InnerExceptions}{NewLine}{StackTrace}",
            ProviderName, Title, exception.GetType().FullName, Redact(exception.Message), DescribeInnerExceptions(exception),
            Environment.NewLine, exception.StackTrace);
    }

    private string DescribeInnerExceptions(Exception exception)
    {
        const int maximumCount = 8;
        var builder = new StringBuilder();
        var pending = new Queue<Exception>();
        EnqueueInnerExceptions(exception, pending);
        for (var count = 0; count < maximumCount && pending.TryDequeue(out var inner); count++)
        {
            builder.Append(Environment.NewLine).Append(" ---> ").Append(inner.GetType().FullName)
                .Append(": ").Append(Redact(inner.Message));
            EnqueueInnerExceptions(inner, pending);
        }

        if (pending.Count > 0)
        {
            builder.Append(Environment.NewLine).Append(" ---> ...");
        }

        return builder.ToString();
    }

    // An aggregate's InnerException is only its first one.
    private static void EnqueueInnerExceptions(Exception exception, Queue<Exception> pending)
    {
        if (exception is AggregateException aggregate)
        {
            foreach (var inner in aggregate.InnerExceptions)
            {
                pending.Enqueue(inner);
            }
        }
        else if (exception.InnerException is { } inner)
        {
            pending.Enqueue(inner);
        }
    }

    // Whether, and how, _compactionFloor holds back the next compaction.
    private enum CompactionBrake
    {
        None,

        // A compaction just ran; the first request after it sets the floor.
        Measuring,

        MeasuredFloor,

        FailedSummaryFloor
    }

    private readonly record struct PendingCompaction(
        IChatClient Client, string Model, int MaxTokens, long FirstRequestInputTokens, long LastRequestInputTokens, AgentEffort? Effort);
}
