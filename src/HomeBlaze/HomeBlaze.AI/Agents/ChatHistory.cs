using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.AI;

namespace HomeBlaze.AI.Agents;

/// <summary>
/// The result of <see cref="ChatHistory.CompactAsync"/>.
/// </summary>
/// <param name="Outcome">Whether the history was compacted.</param>
/// <param name="Usage">The usage of the summarizing call, or null when no call was made or it reported none.</param>
internal readonly record struct ChatHistoryCompaction(ChatHistoryCompactionOutcome Outcome, UsageDetails? Usage);

/// <summary>
/// Whether <see cref="ChatHistory.CompactAsync"/> compacted the history.
/// </summary>
internal enum ChatHistoryCompactionOutcome
{
    /// <summary>The older messages were replaced by a new summary.</summary>
    Compacted,

    /// <summary>The history holds at most one exchange, so nothing could be summarized and no model call was made.</summary>
    NothingToCompact,

    /// <summary>The model returned no summary or ran out of output tokens; the history is unchanged.</summary>
    SummaryIncomplete
}

/// <summary>
/// The chat session of a <see cref="ChatClientAgentBase"/>: the messages since the last compaction plus a summary of
/// everything older.
/// </summary>
/// <remarks>
/// Not thread-safe; the owning agent uses it from one turn at a time. Stored messages are normalized so that a
/// restored history sends the same request bytes as the original, which keeps the prompt cache valid.
/// </remarks>
internal sealed class ChatHistory
{
    private const int ToolResultPreviewLength = 500;
    private const string SummaryPropertyName = "summary";
    private const string MessagesPropertyName = "messages";

    // FunctionResultContent.Exception is not serialized, but the client sends is_error from it.
    private const string IsErrorPropertyName = "isError";

    // Under-estimates JSON, which tokenizes denser than prose, so a decision on the estimate stays conservative.
    private const int CharactersPerToken = 4;

    private const string SummarizerInstructions =
        "Summarize this conversation between an operator and an agent. Keep facts, decisions, open questions and values the agent may need later. Be concise.";

    // The source-generated contracts of Microsoft.Extensions.AI cover messages, their content types and the tool
    // values the clients themselves serialize, so persisting and describing them needs no further metadata.
    private static readonly JsonTypeInfo<IList<ChatMessage>> MessagesTypeInfo =
        (JsonTypeInfo<IList<ChatMessage>>)AIJsonUtilities.DefaultOptions.GetTypeInfo(typeof(IList<ChatMessage>));

    private static readonly JsonTypeInfo<object?> ValueTypeInfo =
        (JsonTypeInfo<object?>)AIJsonUtilities.DefaultOptions.GetTypeInfo(typeof(object));

    private readonly List<ChatMessage> _messages = [];

    /// <summary>Messages since the last compaction, oldest first.</summary>
    internal IReadOnlyList<ChatMessage> Messages => _messages;

    /// <summary>A summary of the compacted conversation, or null.</summary>
    public string? Summary { get; private set; }

    /// <summary>
    /// The messages of a request: system prompt, summary (as a user message), history, then the new user message.
    /// </summary>
    public IReadOnlyList<ChatMessage> BuildRequestMessages(string systemPrompt, string userMessage)
    {
        var messages = new List<ChatMessage>(_messages.Count + 3) { new(ChatRole.System, systemPrompt) };
        if (Summary is not null)
        {
            messages.Add(new ChatMessage(ChatRole.User, "Summary of the earlier conversation:\n" + Summary));
        }

        messages.AddRange(_messages);
        messages.Add(new ChatMessage(ChatRole.User, userMessage));
        return messages;
    }

    /// <summary>
    /// Appends a completed exchange without its reasoning. Tool results are stored as the JSON text the client sends.
    /// </summary>
    public void Append(ChatMessage userMessage, IEnumerable<ChatMessage> responseMessages)
    {
        // Reasoning signatures are bound to the exact request they were produced for, which a later turn changes.
        _messages.Add(userMessage);
        foreach (var message in responseMessages)
        {
            if (ToStoredMessage(message) is { } stored)
            {
                _messages.Add(stored);
            }
        }
    }

    /// <summary>
    /// Summarizes the older messages into <see cref="Summary"/> with one extra model call. The split is placed
    /// before a plain user message, so a tool call and its result are never separated, and keeps the longest tail
    /// whose estimated size is at most <paramref name="keepFraction"/> of the history, but at least the last
    /// exchange. The history is left unchanged when the call fails, returns no text or runs out of output tokens.
    /// Returns the outcome with the usage of the call.
    /// </summary>
    /// <param name="client">The client of the summarizing call.</param>
    /// <param name="options">The options of the summarizing call, for example its model and output token limit.</param>
    /// <param name="keepFraction">The share of the history, by estimated size, to keep unsummarized.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    public async Task<ChatHistoryCompaction> CompactAsync(
        IChatClient client, ChatOptions? options = null, double keepFraction = 0.5, CancellationToken cancellationToken = default)
    {
        var split = FindSplit(keepFraction, out _);
        if (split <= 0)
        {
            return new ChatHistoryCompaction(ChatHistoryCompactionOutcome.NothingToCompact, Usage: null);
        }

        var transcript = new StringBuilder();
        if (Summary is not null)
        {
            transcript.Append("Earlier summary:\n").AppendLine(Summary);
        }

        for (var index = 0; index < split; index++)
        {
            AppendDescription(transcript, _messages[index]);
        }

        var response = await client.GetResponseAsync(
        [
            new ChatMessage(ChatRole.System, SummarizerInstructions),
            new ChatMessage(ChatRole.User, transcript.ToString())
        ], options, cancellationToken);

        var summary = response.Text;
        if (string.IsNullOrWhiteSpace(summary) || response.FinishReason == ChatFinishReason.Length)
        {
            return new ChatHistoryCompaction(ChatHistoryCompactionOutcome.SummaryIncomplete, response.Usage);
        }

        Summary = summary;
        _messages.RemoveRange(0, split);
        return new ChatHistoryCompaction(ChatHistoryCompactionOutcome.Compacted, response.Usage);
    }

    /// <summary>
    /// Estimates the tokens of the messages that <see cref="CompactAsync"/> with the same
    /// <paramref name="keepFraction"/> would summarize, or zero when it would summarize nothing. The current summary
    /// is not counted, because compacting replaces it rather than removes it.
    /// </summary>
    /// <param name="keepFraction">The share of the history, by estimated size, to keep unsummarized.</param>
    public long EstimateSummarizableTokens(double keepFraction)
    {
        FindSplit(keepFraction, out var summarizableLength);
        return summarizableLength / CharactersPerToken;
    }

    /// <summary>Serializes the summary and messages for the session file.</summary>
    public string Serialize()
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Encoder = AIJsonUtilities.DefaultOptions.Encoder }))
        {
            writer.WriteStartObject();
            writer.WriteString(SummaryPropertyName, Summary);
            writer.WritePropertyName(MessagesPropertyName);
            JsonSerializer.Serialize(writer, _messages, MessagesTypeInfo);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    /// <summary>Restores a history written by <see cref="Serialize"/>.</summary>
    /// <exception cref="JsonException">The content is not a valid history.</exception>
    public static ChatHistory Deserialize(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("The history must be a JSON object.");
        }

        var history = new ChatHistory();
        if (root.TryGetProperty(SummaryPropertyName, out var summary) && summary.ValueKind == JsonValueKind.String)
        {
            history.Summary = summary.GetString();
        }

        var restored = DeserializeMessages(root);
        if (restored is not null)
        {
            foreach (var message in restored)
            {
                if (message is not null)
                {
                    RestoreToolResults(message);
                    history._messages.Add(message);
                }
            }
        }

        return history;
    }

    private static ChatMessage? ToStoredMessage(ChatMessage message)
    {
        var contents = new List<AIContent>(message.Contents.Count);
        foreach (var content in message.Contents)
        {
            switch (content)
            {
                // Server tool blocks, of the web tools and of the code execution they filter results with, hold the
                // fetched web content; later turns get the answer that used it. Reasoning is dropped as described above.
                case TextReasoningContent:
                case ToolCallContent and not FunctionCallContent:
                case ToolResultContent and not FunctionResultContent:
                    break;
                case FunctionResultContent result:
                    contents.Add(NormalizeToolResult(result));
                    break;
                default:
                    contents.Add(content);
                    break;
            }
        }

        if (contents.Count == 0)
        {
            return null;
        }

        return new ChatMessage(message.Role, contents)
        {
            AuthorName = message.AuthorName,
            MessageId = message.MessageId,
            CreatedAt = message.CreatedAt,
            AdditionalProperties = message.AdditionalProperties
        };
    }

    private static FunctionResultContent NormalizeToolResult(FunctionResultContent result)
    {
        // The client sends strings as they are, content as content blocks, and anything else as its JSON text.
        // Content results are restored as JSON text, which the client sends differently; no tool returns content today.
        var value = result.Result is null or string or AIContent or IEnumerable<AIContent>
            ? result.Result
            : JsonSerializer.Serialize(result.Result, ValueTypeInfo);

        var normalized = new FunctionResultContent(result.CallId, value)
        {
            Exception = result.Exception,
            AdditionalProperties = result.AdditionalProperties
        };

        if (result.Exception is not null)
        {
            var properties = result.AdditionalProperties is { } existing ? new AdditionalPropertiesDictionary(existing) : [];
            properties[IsErrorPropertyName] = true;
            normalized.AdditionalProperties = properties;
        }

        return normalized;
    }

    private static IList<ChatMessage>? DeserializeMessages(JsonElement root)
    {
        if (!root.TryGetProperty(MessagesPropertyName, out var messages) || messages.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        try
        {
            return messages.Deserialize(MessagesTypeInfo);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or InvalidOperationException)
        {
            // Content constructors reject invalid values, for example a null or empty role.
            throw new JsonException("The history contains an invalid message: " + exception.Message, exception);
        }
    }

    private static void RestoreToolResults(ChatMessage message)
    {
        foreach (var content in message.Contents)
        {
            if (content is not FunctionResultContent result)
            {
                continue;
            }

            if (result.Result is JsonElement element)
            {
                result.Result = element.ValueKind == JsonValueKind.String ? element.GetString() : element.GetRawText();
            }

            if (result.AdditionalProperties?.TryGetValue(IsErrorPropertyName, out var isError) == true &&
                isError is true or JsonElement { ValueKind: JsonValueKind.True })
            {
                // Only marks the restored result as failed, so the request flags it as an error again.
                result.Exception = new InvalidOperationException("The tool call failed.");
            }
        }
    }

    private int FindSplit(double keepFraction, out long summarizableLength)
    {
        var lengths = new long[_messages.Count];
        long total = 0;
        for (var index = 0; index < _messages.Count; index++)
        {
            lengths[index] = EstimateLength(_messages[index]);
            total += lengths[index];
        }

        var keepLimit = double.Clamp(keepFraction, 0, 1) * total;
        var lastPlainUserMessage = 0;
        long lastExchangeLength = 0;
        long tail = 0;
        var split = 0;
        long keptLength = 0;
        for (var index = _messages.Count - 1; index > 0; index--)
        {
            tail += lengths[index];
            if (IsPlainUserMessage(_messages[index]))
            {
                if (lastPlainUserMessage == 0)
                {
                    lastPlainUserMessage = index;
                    lastExchangeLength = tail;
                }

                if (tail <= keepLimit)
                {
                    split = index;
                    keptLength = tail;
                }
            }
        }

        if (split == 0)
        {
            // At least the last exchange stays, even when it alone is larger than the share to keep.
            split = lastPlainUserMessage;
            keptLength = lastExchangeLength;
        }

        summarizableLength = split > 0 ? total - keptLength : 0;
        return split;
    }

    private static long EstimateLength(ChatMessage message)
    {
        long length = 0;
        foreach (var content in message.Contents)
        {
            length += content switch
            {
                TextContent text => text.Text.Length,
                FunctionCallContent call => call.Name.Length + JsonSerializer.Serialize<object?>(call.Arguments, ValueTypeInfo).Length,
                FunctionResultContent { Result: string text } => text.Length,
                FunctionResultContent result => JsonSerializer.Serialize(result.Result, ValueTypeInfo).Length,
                _ => 0
            };
        }

        return length;
    }

    private static bool IsPlainUserMessage(ChatMessage message) =>
        message.Role == ChatRole.User && message.Contents.All(content => content is TextContent);

    private static void AppendDescription(StringBuilder transcript, ChatMessage message)
    {
        transcript.Append(message.Role.Value).Append(':');
        foreach (var content in message.Contents)
        {
            switch (content)
            {
                case TextContent text:
                    transcript.Append(' ').Append(text.Text);
                    break;
                case FunctionCallContent call:
                    transcript.Append(" [called ").Append(call.Name).Append(' ')
                        .Append(JsonSerializer.Serialize<object?>(call.Arguments, ValueTypeInfo)).Append(']');
                    break;
                case FunctionResultContent { Result: string text }:
                    transcript.Append(" [result ").Append(Truncate(text)).Append(']');
                    break;
                case FunctionResultContent result:
                    transcript.Append(" [result ").Append(Truncate(JsonSerializer.Serialize(result.Result, ValueTypeInfo))).Append(']');
                    break;
            }
        }

        transcript.AppendLine();
    }

    private static string Truncate(string text) =>
        text.Length <= ToolResultPreviewLength ? text : text[..ToolResultPreviewLength] + "...";
}
