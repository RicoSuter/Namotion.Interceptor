using System.Net;
using System.Text.Json;
using Anthropic;
using HomeBlaze.AI.Agents;
using Microsoft.Extensions.AI;
using Xunit;

namespace HomeBlaze.AI.Anthropic.Tests;

public class ChatHistoryRequestTests
{
    [Fact]
    public async Task WhenRestored_ThenTheRequestMessagesAreTheSameAsBefore()
    {
        // Arrange
        var history = new ChatHistory();
        history.Append(new ChatMessage(ChatRole.User, "Grüße, how warm is it?"),
        [
            new ChatMessage(ChatRole.Assistant,
            [
                new FunctionCallContent("call1", "get_property", new Dictionary<string, object?> { ["path"] = "/Temperature" }),
                new FunctionCallContent("call2", "browse", new Dictionary<string, object?> { ["path"] = "/" }),
                new FunctionCallContent("call3", "set_property", new Dictionary<string, object?> { ["path"] = "/Mode" })
            ]),
            new ChatMessage(ChatRole.Tool,
            [
                new FunctionResultContent("call1", new Dictionary<string, object?> { ["value"] = 21.5, ["unit"] = "°C" }),
                new FunctionResultContent("call2", "root"),
                new FunctionResultContent("call3", "Error: Function failed.") { Exception = new InvalidOperationException("failed") }
            ]),
            new ChatMessage(ChatRole.Assistant, "It is 21.5 °C.")
        ]);

        // Act
        var restored = ChatHistory.Deserialize(history.Serialize());
        var original = await CaptureRequestMessagesAsync(history);
        var afterRestore = await CaptureRequestMessagesAsync(restored);

        // Assert
        Assert.Equal(original, afterRestore);
        var results = restored.Messages[2].Contents.Cast<FunctionResultContent>().ToList();
        Assert.All(results, result => Assert.IsType<string>(result.Result));
        var value = JsonDocument.Parse((string)results[0].Result!).RootElement;
        Assert.Equal(21.5, value.GetProperty("value").GetDouble());
        Assert.Equal("°C", value.GetProperty("unit").GetString());
        var toolResults = JsonDocument.Parse(afterRestore).RootElement.EnumerateArray()
            .Where(message => message.GetProperty("content").ValueKind == JsonValueKind.Array)
            .SelectMany(message => message.GetProperty("content").EnumerateArray())
            .Where(block => block.GetProperty("type").GetString() == "tool_result")
            .ToList();
        Assert.Equal(3, toolResults.Count);
        Assert.True(toolResults[2].GetProperty("is_error").GetBoolean());
        Assert.False(toolResults[1].GetProperty("is_error").GetBoolean());
    }

    private static async Task<string> CaptureRequestMessagesAsync(ChatHistory history)
    {
        var handler = new CapturingHandler();
        var client = new AnthropicClient { ApiKey = "test-key", HttpClient = new HttpClient(handler), MaxRetries = 0 }
            .AsIChatClient(defaultModelId: "claude-sonnet-5", defaultMaxOutputTokens: 1000);
        await Assert.ThrowsAnyAsync<Exception>(() => client.GetResponseAsync(history.BuildRequestMessages("SYSTEM", "next")));
        return JsonDocument.Parse(handler.Body!).RootElement.GetProperty("messages").GetRawText();
    }

    private sealed class CapturingHandler : HttpMessageHandler
    {
        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.NotNull(request.Content);
            Body = await request.Content.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.BadRequest)
            {
                Content = new StringContent("""{"type":"error","error":{"type":"invalid_request_error","message":"captured"}}""")
            };
        }
    }
}
