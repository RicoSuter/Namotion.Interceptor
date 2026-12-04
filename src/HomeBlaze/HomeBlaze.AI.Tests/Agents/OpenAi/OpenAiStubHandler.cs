using System.Net;
using System.Text;
using System.Text.Json;
using Xunit;

namespace HomeBlaze.AI.Tests.Agents.OpenAi;

/// <summary>A request the OpenAI client sent, with its URL, Authorization header and body.</summary>
internal sealed record OpenAiCapturedRequest(Uri? RequestUri, string? Authorization, string Body);

/// <summary>
/// Answers each request with the next of its responses, the last one again once all were sent, or throws the
/// exception of a response, and records the requests.
/// </summary>
internal sealed class OpenAiStubHandler : HttpMessageHandler
{
    private readonly Func<HttpResponseMessage>[] _responses;

    private OpenAiStubHandler(Func<HttpResponseMessage>[] responses) => _responses = responses;

    public List<OpenAiCapturedRequest> Requests { get; } = [];

    /// <summary>Answers each request with the next event stream.</summary>
    public static OpenAiStubHandler Streams(params string[] streams) => Sequence(streams.Select(Sse).ToArray());

    /// <summary>Answers each request with the next response, built with <see cref="Sse"/> or <see cref="Json"/>.</summary>
    public static OpenAiStubHandler Sequence(params Func<HttpResponseMessage>[] responses) => new(responses);

    /// <summary>An event stream response for <see cref="Sequence"/>.</summary>
    public static Func<HttpResponseMessage> Sse(string stream) => () => EventStream(stream);

    /// <summary>A JSON response for <see cref="Sequence"/>, as a request without streaming gets.</summary>
    public static Func<HttpResponseMessage> Json(string body) =>
        () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    /// <summary>A Chat Completions response without streaming, as the summary request gets.</summary>
    public static string ChatSummary(string text) =>
        JsonSerializer.Serialize(new
        {
            id = "c2",
            @object = "chat.completion",
            created = 1,
            model = "m",
            choices = new[] { new { index = 0, message = new { role = "assistant", content = text }, finish_reason = "stop" } },
            usage = new { prompt_tokens = 10, completion_tokens = 5, total_tokens = 15 }
        });

    /// <summary>A Responses response without streaming, as the summary request gets.</summary>
    public static string ResponsesSummary(string text) =>
        JsonSerializer.Serialize(new
        {
            id = "resp_2",
            @object = "response",
            created_at = 1,
            status = "completed",
            model = "m",
            output = new[]
            {
                new
                {
                    type = "message",
                    id = "msg_2",
                    status = "completed",
                    role = "assistant",
                    content = new[] { new { type = "output_text", text, annotations = Array.Empty<object>() } }
                }
            },
            usage = new
            {
                input_tokens = 10,
                input_tokens_details = new { cached_tokens = 0 },
                output_tokens = 5,
                output_tokens_details = new { reasoning_tokens = 0 },
                total_tokens = 15
            }
        });

    /// <summary>Answers every request with an error status and body.</summary>
    public static OpenAiStubHandler Error(HttpStatusCode statusCode, string body) =>
        new([() => new HttpResponseMessage(statusCode) { Content = new StringContent(body, Encoding.UTF8, "application/json") }]);

    /// <summary>Throws the exception for every request, as a refused connection does.</summary>
    public static OpenAiStubHandler Throws(Exception exception) => new([() => throw exception]);

    /// <summary>Answers with a stream that sends <paramref name="stream"/> and then fails with an <see cref="IOException"/>.</summary>
    public static OpenAiStubHandler BreaksAfter(string stream) =>
        new([() => EventStream(new BreakingStream(Encoding.UTF8.GetBytes(stream)))]);

    /// <summary>The body of an API error response.</summary>
    public static string ErrorBody(string message, string? code = null) =>
        JsonSerializer.Serialize(new { error = new { message, type = "invalid_request_error", code } });

    /// <summary>A Chat Completions stream that answers with text.</summary>
    public static string ChatText(string text, int inputTokens = 100, int cachedTokens = 0) =>
        ChatChunk(new { role = "assistant", content = text }, null) +
        ChatChunk(new { }, "stop") +
        ChatUsage(inputTokens, cachedTokens, 5);

    /// <summary>A Chat Completions stream that calls one tool.</summary>
    public static string ChatToolCall(string callId, string name, string argumentsJson) =>
        ChatChunk(new
        {
            role = "assistant",
            tool_calls = new[] { new { index = 0, id = callId, type = "function", function = new { name, arguments = argumentsJson } } }
        }, null) +
        ChatChunk(new { }, "tool_calls") +
        ChatUsage(100, 0, 10);

    /// <summary>A Responses stream that answers with text.</summary>
    public static string ResponsesText(string text, int inputTokens = 100, int cachedTokens = 0)
    {
        var message = new
        {
            type = "message",
            id = "msg_1",
            status = "completed",
            role = "assistant",
            content = new[] { new { type = "output_text", text, annotations = Array.Empty<object>() } }
        };
        return ResponsesEvent("response.output_text.delta", new
            {
                type = "response.output_text.delta", sequence_number = 1, item_id = "msg_1", output_index = 0, content_index = 0, delta = text
            }) +
            ResponsesEvent("response.output_item.done", new { type = "response.output_item.done", sequence_number = 2, output_index = 0, item = message }) +
            ResponsesCompleted([message], inputTokens, cachedTokens, 5);
    }

    /// <summary>A Responses stream with a reasoning item and one tool call.</summary>
    public static string ResponsesToolCall(string callId, string name, string argumentsJson, string encryptedReasoning)
    {
        var reasoning = new
        {
            type = "reasoning",
            id = "rs_1",
            summary = new[] { new { type = "summary_text", text = "Need the value." } },
            encrypted_content = encryptedReasoning
        };
        var call = new { type = "function_call", id = "fc_1", call_id = callId, name, arguments = argumentsJson, status = "completed" };
        return ResponsesEvent("response.output_item.done", new { type = "response.output_item.done", sequence_number = 1, output_index = 0, item = reasoning }) +
            ResponsesEvent("response.output_item.done", new { type = "response.output_item.done", sequence_number = 2, output_index = 1, item = call }) +
            ResponsesCompleted([reasoning, call], 100, 0, 10);
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Assert.NotNull(request.Content);
        Requests.Add(new OpenAiCapturedRequest(
            request.RequestUri,
            request.Headers.Authorization?.ToString(),
            await request.Content.ReadAsStringAsync(cancellationToken)));
        return _responses[Math.Min(Requests.Count, _responses.Length) - 1]();
    }

    private static HttpResponseMessage EventStream(string stream) =>
        EventStream(new NonSeekableStream(new MemoryStream(Encoding.UTF8.GetBytes(stream))));

    private static HttpResponseMessage EventStream(Stream stream)
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(stream) };
        response.Content.Headers.ContentType = new("text/event-stream");
        return response;
    }

    private static string ChatChunk(object delta, string? finishReason) =>
        "data: " + JsonSerializer.Serialize(new
        {
            id = "c1",
            @object = "chat.completion.chunk",
            created = 1,
            model = "m",
            choices = new[] { new { index = 0, delta, finish_reason = finishReason } }
        }) + "\n\n";

    private static string ChatUsage(int inputTokens, int cachedTokens, int outputTokens) =>
        "data: " + JsonSerializer.Serialize(new
        {
            id = "c1",
            @object = "chat.completion.chunk",
            created = 1,
            model = "m",
            choices = Array.Empty<object>(),
            usage = new
            {
                prompt_tokens = inputTokens,
                prompt_tokens_details = new { cached_tokens = cachedTokens },
                completion_tokens = outputTokens,
                total_tokens = inputTokens + outputTokens
            }
        }) + "\n\ndata: [DONE]\n\n";

    private static string ResponsesEvent(string type, object data) =>
        $"event: {type}\ndata: {JsonSerializer.Serialize(data)}\n\n";

    private static string ResponsesCompleted(object[] output, int inputTokens, int cachedTokens, int outputTokens) =>
        ResponsesEvent("response.completed", new
        {
            type = "response.completed",
            sequence_number = 9,
            response = new
            {
                id = "resp_1",
                @object = "response",
                created_at = 1,
                status = "completed",
                model = "m",
                output,
                usage = new
                {
                    input_tokens = inputTokens,
                    input_tokens_details = new { cached_tokens = cachedTokens },
                    output_tokens = outputTokens,
                    output_tokens_details = new { reasoning_tokens = 0 },
                    total_tokens = inputTokens + outputTokens
                }
            }
        });

    private sealed class NonSeekableStream(Stream inner) : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            inner.ReadAsync(buffer, cancellationToken);

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
            }

            base.Dispose(disposing);
        }
    }

    private sealed class BreakingStream(byte[] prefix) : Stream
    {
        private int _position;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => ReadPrefix(buffer.AsSpan(offset, count));

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(ReadPrefix(buffer.Span));

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        private int ReadPrefix(Span<byte> buffer)
        {
            if (_position >= prefix.Length)
            {
                throw new IOException("The response ended prematurely.");
            }

            var count = Math.Min(buffer.Length, prefix.Length - _position);
            prefix.AsSpan(_position, count).CopyTo(buffer);
            _position += count;
            return count;
        }
    }
}
