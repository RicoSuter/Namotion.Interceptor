using System.ClientModel.Primitives;
using System.Net;
using System.Text.Json;
using HomeBlaze.Abstractions;
using HomeBlaze.AI.Agents;
using HomeBlaze.AI.Agents.OpenAi;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using OpenAI;
using Xunit;

namespace HomeBlaze.AI.Tests.Agents.OpenAi;

// A plain subclass, like FakeAgent: no intercepted properties of its own.
public class TestableOpenAiAgent : OpenAiAgent
{
    public TestableOpenAiAgent(AgentServices services)
        : base(services, NullLogger<OpenAiAgent>.Instance)
    {
    }

    internal OpenAiStubHandler Handler { get; set; } = OpenAiStubHandler.Streams(OpenAiStubHandler.ChatText("Hello world"));

    /// <summary>Retries of the SDK; zero keeps tests from waiting between attempts.</summary>
    public int MaxRetries { get; set; }

    public int CreatedClientCount { get; private set; }

    protected override HttpClient HttpClient => new(Handler, disposeHandler: false);

    protected override OpenAIClientOptions CreateClientOptions()
    {
        var options = base.CreateClientOptions();
        options.RetryPolicy = new ClientRetryPolicy(MaxRetries);
        return options;
    }

    protected override IChatClient CreateChatClient(Uri endpoint, string apiKey, OpenAiApi api, string model)
    {
        CreatedClientCount++;
        return base.CreateChatClient(endpoint, apiKey, api, model);
    }
}

public class OpenAiAgentTests
{
    private const string ApiKey = "sk-openai-test-key-1234";
    private const string LocalEndpoint = "http://localhost:11434/v1";

    private static Task<AgentTestContext<TestableOpenAiAgent>> StartAsync(Action<TestableOpenAiAgent>? configure = null) =>
        AgentTestContext<TestableOpenAiAgent>.StartAsync(
            services => new TestableOpenAiAgent(services),
            agent =>
            {
                agent.ApiKey = ApiKey;
                agent.Model = "gpt-test";
                configure?.Invoke(agent);
            });

    private static JsonElement Body(OpenAiCapturedRequest request) => JsonDocument.Parse(request.Body).RootElement;

    private static void RespondWithToolCallThenAnswer(TestableOpenAiAgent agent)
    {
        agent.AllowedTools = ["get_property"];
        agent.Handler = agent.Api == OpenAiApi.Responses
            ? OpenAiStubHandler.Streams(
                OpenAiStubHandler.ResponsesToolCall("call_1", "get_property", """{"path":"/Temperature"}""", "opaque-reasoning"),
                OpenAiStubHandler.ResponsesText("It is 21.5."))
            : OpenAiStubHandler.Streams(
                OpenAiStubHandler.ChatToolCall("call_1", "get_property", """{"path":"/Temperature"}"""),
                OpenAiStubHandler.ChatText("It is 21.5."));
    }

    [Fact]
    public async Task WhenTheEndpointIsEmpty_ThenTheRequestGoesToOpenAiWithTheKey()
    {
        // Arrange
        await using var test = await StartAsync();

        // Act
        await test.Agent.SendMessageAsync("hello", CancellationToken.None);

        // Assert
        var request = Assert.Single(test.Agent.Handler.Requests);
        Assert.Equal("https://api.openai.com/v1/chat/completions", request.RequestUri?.ToString());
        Assert.Equal("Bearer " + ApiKey, request.Authorization);
        Assert.Equal("Hello world", test.Agent.Timeline.Entries[^1].Text);
    }

    [Fact]
    public async Task WhenNoApiKeyIsSet_ThenThePlaceholderIsSentAndTheTurnSucceeds()
    {
        // Arrange
        await using var test = await StartAsync(agent =>
        {
            agent.ApiKey = null;
            agent.Endpoint = LocalEndpoint;
        });

        // Act
        await test.Agent.SendMessageAsync("hello", CancellationToken.None);

        // Assert
        var request = Assert.Single(test.Agent.Handler.Requests);
        Assert.Equal(LocalEndpoint + "/chat/completions", request.RequestUri?.ToString());
        Assert.Equal("Bearer no-key", request.Authorization);
        Assert.Equal(AgentTimelineEntryKind.Assistant, test.Agent.Timeline.Entries[^1].Kind);
    }

    [Theory]
    [InlineData("localhost:11434/v1")]
    [InlineData("ftp://example.com/v1")]
    [InlineData("not a url")]
    public async Task WhenTheEndpointIsInvalid_ThenTheAgentIsUnavailable(string endpoint)
    {
        // Arrange
        await using var test = await StartAsync(agent => agent.Endpoint = endpoint);

        // Act
        test.Agent.RunNow();
        await test.WaitUntilTurnEndedAsync(ServiceStatus.Unavailable);

        // Assert
        Assert.Contains("endpoint", test.Agent.StatusMessage);
        Assert.Empty(test.Agent.Handler.Requests);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("https://my-resource.openai.azure.com/openai/v1/", true)]
    [InlineData("http://localhost:11434/v1", true)]
    [InlineData("localhost:11434/v1", false)]
    [InlineData("ftp://example.com/v1", false)]
    public void WhenAnEndpointIsChecked_ThenOnlyAbsoluteHttpUrlsOrEmptyAreValid(string? endpoint, bool expected)
    {
        // Act
        var isValid = OpenAiAgent.IsValidEndpoint(endpoint);

        // Assert
        Assert.Equal(expected, isValid);
    }

    [Fact]
    public async Task WhenChatCompletionsIsUsed_ThenTheRequestCarriesTheModelLimitEffortAndTools()
    {
        // Arrange
        await using var test = await StartAsync(agent =>
        {
            agent.MaxTokens = 3000;
            agent.Effort = AgentEffort.Low;
            agent.AllowedTools = ["get_property"];
        });

        // Act
        await test.Agent.SendMessageAsync("hello", CancellationToken.None);

        // Assert
        var body = Body(Assert.Single(test.Agent.Handler.Requests));
        Assert.Equal("gpt-test", body.GetProperty("model").GetString());
        Assert.Equal(3000, body.GetProperty("max_completion_tokens").GetInt32());
        Assert.Equal("low", body.GetProperty("reasoning_effort").GetString());
        Assert.Contains(body.GetProperty("tools").EnumerateArray(), tool => tool.GetProperty("function").GetProperty("name").GetString() == "get_property");
        Assert.True(body.GetProperty("stream").GetBoolean());
    }

    [Fact]
    public async Task WhenNoEffortIsSet_ThenTheRequestHasNoReasoningEffort()
    {
        // Arrange
        await using var test = await StartAsync();

        // Act
        await test.Agent.SendMessageAsync("hello", CancellationToken.None);

        // Assert
        Assert.False(Body(Assert.Single(test.Agent.Handler.Requests)).TryGetProperty("reasoning_effort", out _));
    }

    [Fact]
    public async Task WhenResponsesIsUsed_ThenTheRequestIsStatelessAndAsksForTheEncryptedReasoning()
    {
        // Arrange
        await using var test = await StartAsync(agent =>
        {
            agent.Api = OpenAiApi.Responses;
            agent.MaxTokens = 3000;
            agent.Handler = OpenAiStubHandler.Streams(OpenAiStubHandler.ResponsesText("Hello world"));
        });

        // Act
        await test.Agent.SendMessageAsync("hello", CancellationToken.None);

        // Assert
        var request = Assert.Single(test.Agent.Handler.Requests);
        Assert.Equal("https://api.openai.com/v1/responses", request.RequestUri?.ToString());
        var body = Body(request);
        Assert.False(body.GetProperty("store").GetBoolean());
        Assert.Equal(["reasoning.encrypted_content"], body.GetProperty("include").EnumerateArray().Select(item => item.GetString()));
        Assert.Equal("gpt-test", body.GetProperty("model").GetString());
        Assert.Equal(3000, body.GetProperty("max_output_tokens").GetInt32());
        Assert.Equal("Hello world", test.Agent.Timeline.Entries[^1].Text);
    }

    [Theory]
    [InlineData(OpenAiApi.ChatCompletions)]
    [InlineData(OpenAiApi.Responses)]
    public async Task WhenTheModelCallsATool_ThenTheToolRunsAndTheCallIsRecorded(OpenAiApi api)
    {
        // Arrange
        await using var test = await StartAsync(agent =>
        {
            agent.Api = api;
            RespondWithToolCallThenAnswer(agent);
        });
        test.Root.Temperature = 21.5m;

        // Act
        await test.Agent.SendMessageAsync("How warm is it?", CancellationToken.None);

        // Assert
        var reply = test.Agent.Timeline.Entries[^1];
        Assert.Equal("It is 21.5.", reply.Text);
        var call = Assert.Single(reply.ToolCalls);
        Assert.Equal("get_property", call.Name);
        Assert.Contains("21.5", call.ResultPreview);
        Assert.Equal(2, test.Agent.Handler.Requests.Count);
        Assert.Contains("call_1", test.Agent.Handler.Requests[1].Body);
    }

    [Fact]
    public async Task WhenResponsesCallsATool_ThenTheReasoningIsSentBackButNotStored()
    {
        // Arrange
        await using var test = await StartAsync(agent =>
        {
            agent.Api = OpenAiApi.Responses;
            RespondWithToolCallThenAnswer(agent);
        });
        test.Root.Temperature = 21.5m;

        // Act
        await test.Agent.SendMessageAsync("How warm is it?", CancellationToken.None);

        // Assert
        Assert.Contains("opaque-reasoning", test.Agent.Handler.Requests[1].Body);
        Assert.DoesNotContain("opaque-reasoning", await File.ReadAllTextAsync(test.GetDataFilePath(AgentStorage.SessionSuffix)));
    }

    [Fact]
    public async Task WhenTheAgentRestarts_ThenTheHistoryFromTheSessionFileIsSent()
    {
        // Arrange
        await using var test = await StartAsync();
        await test.Agent.SendMessageAsync("first message", CancellationToken.None);
        await test.RestartAgentAsync();

        // Act
        await test.Agent.SendMessageAsync("second message", CancellationToken.None);

        // Assert
        var body = test.Agent.Handler.Requests[^1].Body;
        Assert.Contains("first message", body);
        Assert.Contains("Hello world", body);
        Assert.Contains("second message", body);
    }

    [Fact]
    public async Task WhenTheEndpointChanges_ThenANewClientSendsToTheNewEndpoint()
    {
        // Arrange
        await using var test = await StartAsync();
        await test.Agent.SendMessageAsync("first", CancellationToken.None);

        // Act
        test.Agent.Endpoint = LocalEndpoint;
        await test.Agent.SendMessageAsync("second", CancellationToken.None);

        // Assert
        Assert.Equal(2, test.Agent.CreatedClientCount);
        Assert.Equal(LocalEndpoint + "/chat/completions", test.Agent.Handler.Requests[^1].RequestUri?.ToString());
    }

    [Theory]
    [InlineData(OpenAiApi.ChatCompletions)]
    [InlineData(OpenAiApi.Responses)]
    public async Task WhenTheInputExceedsTheHistoryBudget_ThenTheSummaryRequestHasNoEffortAndIsSaved(OpenAiApi api)
    {
        // Arrange - the first turn has nothing to summarize yet, so the second turn's summary is the third request.
        await using var test = await StartAsync(agent =>
        {
            agent.Api = api;
            agent.Effort = AgentEffort.High;
            agent.HistoryTokenBudget = 50;
            agent.Handler = api == OpenAiApi.Responses
                ? OpenAiStubHandler.Sequence(
                    OpenAiStubHandler.Sse(OpenAiStubHandler.ResponsesText("first answer")),
                    OpenAiStubHandler.Sse(OpenAiStubHandler.ResponsesText("second answer")),
                    OpenAiStubHandler.Json(OpenAiStubHandler.ResponsesSummary("the summary")))
                : OpenAiStubHandler.Sequence(
                    OpenAiStubHandler.Sse(OpenAiStubHandler.ChatText("first answer")),
                    OpenAiStubHandler.Sse(OpenAiStubHandler.ChatText("second answer")),
                    OpenAiStubHandler.Json(OpenAiStubHandler.ChatSummary("the summary")));
        });

        // Act
        await test.Agent.SendMessageAsync("first", CancellationToken.None);
        await test.Agent.SendMessageAsync("second", CancellationToken.None);
        await test.Agent.WaitForTurnGateAsync();

        // Assert
        Assert.Equal(3, test.Agent.Handler.Requests.Count);
        var summary = Body(test.Agent.Handler.Requests[2]);
        Assert.False(summary.TryGetProperty("reasoning_effort", out _));
        Assert.False(summary.TryGetProperty("reasoning", out _));
        Assert.False(summary.TryGetProperty("stream", out var stream) && stream.GetBoolean());
        if (api == OpenAiApi.Responses)
        {
            Assert.False(summary.GetProperty("store").GetBoolean());
        }

        Assert.Contains("the summary", await File.ReadAllTextAsync(test.GetDataFilePath(AgentStorage.SessionSuffix)));
    }

    [Fact]
    public async Task WhenChatAndBackgroundModelsAlternate_ThenEachModelKeepsItsClient()
    {
        // Arrange
        await using var test = await StartAsync(agent => agent.BackgroundModel = "gpt-small");
        await test.Agent.SendMessageAsync("first", CancellationToken.None);
        await test.RunNowAndWaitAsync();

        // Act
        await test.Agent.SendMessageAsync("second", CancellationToken.None);

        // Assert
        Assert.Equal(2, test.Agent.CreatedClientCount);
        Assert.Equal(["gpt-test", "gpt-small", "gpt-test"], test.Agent.Handler.Requests.Select(request => Body(request).GetProperty("model").GetString()));
    }

    [Fact]
    public async Task WhenTheSettingsStayTheSame_ThenTheClientIsReused()
    {
        // Arrange
        await using var test = await StartAsync();

        // Act
        await test.Agent.SendMessageAsync("first", CancellationToken.None);
        await test.Agent.SendMessageAsync("second", CancellationToken.None);

        // Assert
        Assert.Equal(1, test.Agent.CreatedClientCount);
    }
}
