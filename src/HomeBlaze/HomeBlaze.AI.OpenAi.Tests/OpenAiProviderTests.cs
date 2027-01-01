using System.ClientModel.Primitives;
using System.Net;
using System.Text.Json;
using HomeBlaze.Abstractions;
using HomeBlaze.AI.Agents;
using HomeBlaze.Authorization;
using Microsoft.Extensions.AI;
using Namotion.Interceptor.Testing;
using OpenAI;
using Xunit;

namespace HomeBlaze.AI.OpenAi.Tests;

// A plain subclass: no intercepted properties of its own.
internal class TestableOpenAiProvider : OpenAiProvider
{
    internal OpenAiStubHandler Handler { get; set; } = OpenAiStubHandler.Streams(OpenAiStubHandler.ChatText("Hello world"));

    /// <summary>Retries of the SDK, without a delay between attempts.</summary>
    public int MaxRetries { get; set; }

    public int CreatedClientCount { get; set; }

    internal override OpenAiBackend CreateBackend(AgentBackendContext context) => new TestableOpenAiBackend(this, context);
}

internal class TestableOpenAiBackend(TestableOpenAiProvider provider, AgentBackendContext context) : OpenAiBackend(provider, context)
{
    internal override HttpClient HttpClient => new(provider.Handler, disposeHandler: false);

    internal override OpenAIClientOptions CreateClientOptions()
    {
        var options = base.CreateClientOptions();
        options.RetryPolicy = new ImmediateRetryPolicy(provider.MaxRetries);
        return options;
    }

    internal override IChatClient CreateChatClient(Uri endpoint, string apiKey, OpenAiApi api, string model)
    {
        provider.CreatedClientCount++;
        return base.CreateChatClient(endpoint, apiKey, api, model);
    }

    private sealed class ImmediateRetryPolicy(int maxRetries) : ClientRetryPolicy(maxRetries)
    {
        protected override TimeSpan GetNextDelay(PipelineMessage message, int tryCount) => TimeSpan.Zero;
    }
}

public class OpenAiProviderTests
{
    private const string ApiKey = "sk-openai-test-key-1234";
    private const string LocalEndpoint = "http://localhost:11434/v1";

    private static Task<AgentTestContext<TestableOpenAiProvider>> StartAsync(Action<LlmAgent, TestableOpenAiProvider>? configure = null)
    {
        var provider = new TestableOpenAiProvider { ApiKey = ApiKey };
        return AgentTestContext.StartAsync(
            provider,
            agent =>
            {
                agent.Model = "gpt-test";
                configure?.Invoke(agent, provider);
            });
    }

    private static JsonElement Body(OpenAiCapturedRequest request) => JsonDocument.Parse(request.Body).RootElement;

    private static void RespondWithToolCallThenAnswer(TestableOpenAiProvider provider)
    {
        provider.Handler = provider.Api == OpenAiApi.Responses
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
        var request = Assert.Single(test.Provider.Handler.Requests);
        Assert.Equal("https://api.openai.com/v1/chat/completions", request.RequestUri?.ToString());
        Assert.Equal("Bearer " + ApiKey, request.Authorization);
        Assert.Equal("Hello world", test.Agent.Timeline.Entries[^1].Text);
    }

    [Fact]
    public async Task WhenTwoTurnsRun_ThenTheTokenCountersOfTheProviderHoldBoth()
    {
        // Arrange
        await using var test = await StartAsync((_, provider) =>
            provider.Handler = OpenAiStubHandler.Streams(
                OpenAiStubHandler.ChatText("first answer", inputTokens: 100, cachedTokens: 40),
                OpenAiStubHandler.ChatText("second answer", inputTokens: 200)));

        // Act
        await test.Agent.SendMessageAsync("first", CancellationToken.None);
        await test.Agent.SendMessageAsync("second", CancellationToken.None);

        // Assert
        Assert.Equal(300, test.Provider.InputTokenCount);
        Assert.Equal(10, test.Provider.OutputTokenCount);
        Assert.Equal(1, test.Provider.ActiveAgentCount);
    }

    [Fact]
    public async Task WhenNoApiKeyIsSet_ThenThePlaceholderIsSentAndTheTurnSucceeds()
    {
        // Arrange
        await using var test = await StartAsync((_, provider) =>
        {
            provider.ApiKey = null;
            provider.Endpoint = LocalEndpoint;
        });

        // Act
        await test.Agent.SendMessageAsync("hello", CancellationToken.None);

        // Assert
        var request = Assert.Single(test.Provider.Handler.Requests);
        Assert.Equal(LocalEndpoint + "/chat/completions", request.RequestUri?.ToString());
        Assert.Equal("Bearer no-key", request.Authorization);
        Assert.Equal(AgentTimelineEntryKind.Assistant, test.Agent.Timeline.Entries[^1].Kind);
    }

    [Theory]
    [InlineData("localhost:11434/v1")]
    [InlineData("ftp://example.com/v1")]
    [InlineData("not a url")]
    [InlineData("https://user:secret@proxy.example.com/v1")]
    [InlineData("https://proxy.example.com/v1?api-key=secret")]
    [InlineData("https://proxy.example.com/v1#api-key=secret")]
    public async Task WhenTheEndpointIsInvalid_ThenTheAgentIsUnavailable(string endpoint)
    {
        // Arrange
        await using var test = await StartAsync((agent, provider) => provider.Endpoint = endpoint);

        // Act
        test.Agent.RunNow();
        await test.WaitUntilTurnEndedAsync(ServiceStatus.Unavailable);

        // Assert
        Assert.Contains("endpoint", test.Agent.StatusMessage);
        Assert.DoesNotContain("secret", test.Agent.StatusMessage);
        Assert.Empty(test.Provider.Handler.Requests);
    }

    [Fact]
    public async Task WhenTheAgentSetsNoModel_ThenTheRequestUsesTheModelOfTheProvider()
    {
        // Arrange
        await using var test = await StartAsync((agent, provider) =>
        {
            agent.Model = null;
            provider.Model = "m";
        });

        // Act
        await test.Agent.SendMessageAsync("hello", CancellationToken.None);

        // Assert
        Assert.Equal("m", Body(Assert.Single(test.Provider.Handler.Requests)).GetProperty("model").GetString());
    }

    [Fact]
    public async Task WhenNeitherTheAgentNorTheProviderSetsAModel_ThenTheAgentIsUnavailable()
    {
        // Arrange
        await using var test = await StartAsync((agent, _) => agent.Model = null);

        // Act
        test.Agent.RunNow();
        await test.WaitUntilTurnEndedAsync(ServiceStatus.Unavailable);

        // Assert
        Assert.Equal("Set the model of the agent or a default model on its provider.", test.Agent.StatusMessage);
        Assert.Empty(test.Provider.Handler.Requests);
    }

    [Fact]
    public async Task WhenTheInvalidEndpointIsFixedOnTheProvider_ThenThePauseOfTheAgentIsLifted()
    {
        // Arrange: the key is optional, so an invalid endpoint is the configuration failure of this provider.
        await using var test = await StartAsync((_, provider) => provider.Endpoint = "not a url");
        test.Agent.RunNow();
        await test.WaitUntilTurnEndedAsync(ServiceStatus.Unavailable);

        // Act
        test.Provider.Endpoint = LocalEndpoint;
        await test.Provider.ApplyConfigurationAsync(CancellationToken.None);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => test.Agent is { Status: ServiceStatus.Running, StatusMessage: "Idle" });
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("https://my-resource.openai.azure.com/openai/v1/", true)]
    [InlineData("http://localhost:11434/v1", true)]
    [InlineData("localhost:11434/v1", false)]
    [InlineData("ftp://example.com/v1", false)]
    [InlineData("https://user:secret@proxy.example.com/v1", false)]
    [InlineData("https://user@proxy.example.com/v1", false)]
    [InlineData("https://proxy.example.com/v1?api-key=secret", false)]
    [InlineData("https://proxy.example.com/v1#api-key=secret", false)]
    public void WhenAnEndpointIsChecked_ThenOnlyAbsoluteHttpUrlsWithoutCredentialsQueryOrFragmentOrEmptyAreValid(string? endpoint, bool expected)
    {
        // Act
        var isValid = OpenAiProvider.IsValidEndpoint(endpoint);

        // Assert
        Assert.Equal(expected, isValid);
    }

    [Fact]
    public async Task WhenChatCompletionsIsUsed_ThenTheRequestCarriesTheModelLimitEffortAndTools()
    {
        // Arrange
        await using var test = await StartAsync((agent, provider) =>
        {
            provider.MaxTokens = 3000;
            agent.Effort = AgentEffort.Low;
        });

        // Act
        await test.Agent.SendMessageAsync("hello", CancellationToken.None);

        // Assert
        var body = Body(Assert.Single(test.Provider.Handler.Requests));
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
        Assert.False(Body(Assert.Single(test.Provider.Handler.Requests)).TryGetProperty("reasoning_effort", out _));
    }

    [Fact]
    public async Task WhenResponsesIsUsed_ThenTheRequestIsStatelessAndAsksForTheEncryptedReasoning()
    {
        // Arrange
        await using var test = await StartAsync((agent, provider) =>
        {
            provider.Api = OpenAiApi.Responses;
            provider.MaxTokens = 3000;
            agent.Effort = AgentEffort.Low;
            provider.Handler = OpenAiStubHandler.Streams(OpenAiStubHandler.ResponsesText("Hello world"));
        });

        // Act
        await test.Agent.SendMessageAsync("hello", CancellationToken.None);

        // Assert
        var request = Assert.Single(test.Provider.Handler.Requests);
        Assert.Equal("https://api.openai.com/v1/responses", request.RequestUri?.ToString());
        var body = Body(request);
        Assert.False(body.GetProperty("store").GetBoolean());
        Assert.Equal(["reasoning.encrypted_content"], body.GetProperty("include").EnumerateArray().Select(item => item.GetString()));
        Assert.Equal("gpt-test", body.GetProperty("model").GetString());
        Assert.Equal(3000, body.GetProperty("max_output_tokens").GetInt32());
        Assert.Equal("low", body.GetProperty("reasoning").GetProperty("effort").GetString());
        Assert.Contains(body.GetProperty("tools").EnumerateArray(), tool => tool.GetProperty("name").GetString() == "get_property");
        Assert.Equal("Hello world", test.Agent.Timeline.Entries[^1].Text);
    }

    [Theory]
    [InlineData(OpenAiApi.ChatCompletions)]
    [InlineData(OpenAiApi.Responses)]
    public async Task WhenTheModelCallsATool_ThenTheToolRunsAndTheCallIsRecorded(OpenAiApi api)
    {
        // Arrange
        await using var test = await StartAsync((_, provider) =>
        {
            provider.Api = api;
            RespondWithToolCallThenAnswer(provider);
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
        Assert.Equal(2, test.Provider.Handler.Requests.Count);
        Assert.Contains("call_1", test.Provider.Handler.Requests[1].Body);
    }

    [Fact]
    public async Task WhenAChatTurnCallsAToolOutsideItsSet_ThenItIsRefused()
    {
        // Arrange - the roles of a reader give no set_property, which the model calls anyway.
        await using var test = await StartAsync((agent, provider) =>
        {
            agent.Roles = [BuiltInRoles.ReaderName];
            provider.Handler = OpenAiStubHandler.Streams(
                OpenAiStubHandler.ChatToolCall("call_1", "set_property", """{"path":"/Temperature","value":30}"""),
                OpenAiStubHandler.ChatText("Done."));
        });
        test.Root.Temperature = 20;

        // Act
        await test.Agent.SendMessageAsync("Make it warmer.", CancellationToken.None);

        // Assert
        AssertSetPropertyRefused(test);
        Assert.Equal("Done.", test.Agent.Timeline.Entries[^1].Text);
    }

    [Fact]
    public async Task WhenABackgroundRunCallsAToolOutsideItsSet_ThenItIsRefused()
    {
        // Arrange - the roles of a reader give no set_property, which the model calls anyway.
        await using var test = await StartAsync((agent, provider) =>
        {
            agent.Roles = [BuiltInRoles.ReaderName];
            provider.Handler = OpenAiStubHandler.Streams(
                OpenAiStubHandler.ChatToolCall("call_1", "set_property", """{"path":"/Temperature","value":30}"""),
                OpenAiStubHandler.ChatText("[quiet] nothing new"));
        });
        test.Root.Temperature = 20;

        // Act
        await test.RunNowAndWaitAsync();

        // Assert
        AssertSetPropertyRefused(test);
        Assert.Equal(AgentTimelineEntryKind.BackgroundRun, test.Agent.Timeline.Entries[^1].Kind);
    }

    // The tool was not offered, its call got an error result instead of running, and no call was recorded.
    private static void AssertSetPropertyRefused(AgentTestContext<TestableOpenAiProvider> test)
    {
        var requests = test.Provider.Handler.Requests;
        Assert.Equal(2, requests.Count);
        Assert.DoesNotContain(Body(requests[0]).GetProperty("tools").EnumerateArray(), tool => tool.GetProperty("function").GetProperty("name").GetString() == "set_property");
        Assert.Contains("not found", requests[1].Body);
        Assert.Equal(20, test.Root.Temperature);
        Assert.Empty(test.Agent.Timeline.Entries[^1].ToolCalls);
    }

    [Fact]
    public async Task WhenResponsesCallsATool_ThenTheReasoningIsSentBackButNotStored()
    {
        // Arrange
        await using var test = await StartAsync((_, provider) =>
        {
            provider.Api = OpenAiApi.Responses;
            RespondWithToolCallThenAnswer(provider);
        });
        test.Root.Temperature = 21.5m;

        // Act
        await test.Agent.SendMessageAsync("How warm is it?", CancellationToken.None);

        // Assert
        Assert.Contains("opaque-reasoning", test.Provider.Handler.Requests[1].Body);
        Assert.DoesNotContain("opaque-reasoning", await File.ReadAllTextAsync(test.GetDataFilePath(AgentStorage.GetSessionSuffix("chat-history"))));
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
        var body = test.Provider.Handler.Requests[^1].Body;
        Assert.Contains("first message", body);
        Assert.Contains("Hello world", body);
        Assert.Contains("second message", body);
    }

    [Theory]
    [InlineData(LocalEndpoint, ApiKey, LocalEndpoint + "/chat/completions", "Bearer " + ApiKey)]
    [InlineData(null, "sk-openai-other-key", "https://api.openai.com/v1/chat/completions", "Bearer sk-openai-other-key")]
    public async Task WhenTheEndpointOrKeyChanges_ThenANewClientSendsWithTheNewSettings(
        string? endpoint, string apiKey, string expectedUri, string expectedAuthorization)
    {
        // Arrange
        await using var test = await StartAsync();
        await test.Agent.SendMessageAsync("first", CancellationToken.None);

        // Act
        test.Provider.Endpoint = endpoint;
        test.Provider.ApiKey = apiKey;
        await test.Agent.SendMessageAsync("second", CancellationToken.None);

        // Assert
        Assert.Equal(2, test.Provider.CreatedClientCount);
        var request = test.Provider.Handler.Requests[^1];
        Assert.Equal(expectedUri, request.RequestUri?.ToString());
        Assert.Equal(expectedAuthorization, request.Authorization);
    }

    [Fact]
    public async Task WhenMoreModelsThanTheCacheHoldsAreUsed_ThenTheCacheStartsOver()
    {
        // Arrange
        await using var test = await StartAsync();
        foreach (var model in new[] { "model-1", "model-2", "model-3", "model-4", "model-5" })
        {
            test.Agent.Model = model;
            await test.Agent.SendMessageAsync("hello", CancellationToken.None);
        }

        // Act
        test.Agent.Model = "model-1";
        await test.Agent.SendMessageAsync("hello", CancellationToken.None);

        // Assert
        Assert.Equal(6, test.Provider.CreatedClientCount);
    }

    [Theory]
    [InlineData(OpenAiApi.ChatCompletions, false, true)]
    [InlineData(OpenAiApi.Responses, true, true)]
    [InlineData(OpenAiApi.ChatCompletions, false, false)]
    [InlineData(OpenAiApi.Responses, true, false)]
    public async Task WhenTheInputExceedsTheHistoryBudget_ThenTheSummaryRequestHasLowEffortOnlyWithAnEffortAndIsSaved(
        OpenAiApi api, bool isStoreDisabled, bool hasEffort)
    {
        // Arrange - the first turn has nothing to summarize yet, so the second turn's summary is the third request.
        await using var test = await StartAsync((agent, provider) =>
        {
            provider.Api = api;
            agent.Effort = hasEffort ? AgentEffort.High : null;
            provider.HistoryTokenBudget = 50;
            provider.Handler = api == OpenAiApi.Responses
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
        Assert.Equal(3, test.Provider.Handler.Requests.Count);
        var summary = Body(test.Provider.Handler.Requests[2]);
        string? effort = null;
        if (api == OpenAiApi.Responses)
        {
            if (summary.TryGetProperty("reasoning", out var reasoning) && reasoning.TryGetProperty("effort", out var nested))
            {
                effort = nested.GetString();
            }
        }
        else if (summary.TryGetProperty("reasoning_effort", out var flat))
        {
            effort = flat.GetString();
        }

        Assert.Equal(hasEffort ? "low" : null, effort);
        Assert.False(summary.TryGetProperty("stream", out var stream) && stream.GetBoolean());
        Assert.Equal(isStoreDisabled, summary.TryGetProperty("store", out var store) && !store.GetBoolean());
        Assert.Contains("the summary", await File.ReadAllTextAsync(test.GetDataFilePath(AgentStorage.GetSessionSuffix("chat-history"))));
    }

    [Fact]
    public async Task WhenChatAndBackgroundModelsAlternate_ThenEachModelKeepsItsClient()
    {
        // Arrange
        await using var test = await StartAsync((agent, _) => agent.BackgroundModel = "gpt-small");
        await test.Agent.SendMessageAsync("first", CancellationToken.None);
        await test.RunNowAndWaitAsync();

        // Act
        await test.Agent.SendMessageAsync("second", CancellationToken.None);

        // Assert
        Assert.Equal(2, test.Provider.CreatedClientCount);
        Assert.Equal(["gpt-test", "gpt-small", "gpt-test"], test.Provider.Handler.Requests.Select(request => Body(request).GetProperty("model").GetString()));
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
        Assert.Equal(1, test.Provider.CreatedClientCount);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, null, ServiceStatus.Unavailable, "rejected the API key", false)]
    [InlineData(HttpStatusCode.Forbidden, null, ServiceStatus.Unavailable, "may not use this model", true)]
    [InlineData(HttpStatusCode.NotFound, null, ServiceStatus.Unavailable, "did not find the model or deployment", true)]
    [InlineData(HttpStatusCode.TooManyRequests, "rate_limit_exceeded", ServiceStatus.Unavailable, "rate limit or quota", true)]
    [InlineData(HttpStatusCode.InternalServerError, null, ServiceStatus.Error, "The endpoint failed", true)]
    [InlineData(HttpStatusCode.BadRequest, "invalid_value", ServiceStatus.Error, "The endpoint failed", true)]
    public async Task WhenTheApiFails_ThenTheFailureIsClassifiedAndTheKeyIsNotShown(
        HttpStatusCode statusCode, string? code, ServiceStatus expectedStatus, string expectedText, bool showsMessage)
    {
        // Arrange
        await using var test = await StartAsync((agent, provider) =>
            provider.Handler = OpenAiStubHandler.Error(statusCode, OpenAiStubHandler.ErrorBody($"Request with key {ApiKey} failed", code)));

        // Act
        await test.Agent.SendMessageAsync("hello", CancellationToken.None);

        // Assert
        var entry = test.Agent.Timeline.Entries[^1];
        Assert.Equal(AgentTimelineEntryKind.Error, entry.Kind);
        Assert.Contains(expectedText, entry.Text);
        Assert.DoesNotContain(ApiKey, entry.Text);
        Assert.DoesNotContain(ApiKey, test.Agent.StatusMessage);
        Assert.Equal(showsMessage, entry.Text?.Contains("Request with key [redacted] failed") == true);
        Assert.Equal(expectedStatus, test.Agent.Status);
    }

    [Theory]
    [InlineData("Input too large.", "context_length_exceeded")]
    [InlineData("the prompt is longer than the context length currently available to the model", null)]
    [InlineData("request (34827 tokens) exceeds the available context size (32768 tokens), try increasing it", null)]
    public async Task WhenThePromptIsTooLong_ThenTheErrorPointsToANewConversation(string message, string? code)
    {
        // Arrange
        await using var test = await StartAsync((agent, provider) =>
            provider.Handler = OpenAiStubHandler.Error(HttpStatusCode.BadRequest, OpenAiStubHandler.ErrorBody(message, code)));

        // Act
        await test.Agent.SendMessageAsync("hello", CancellationToken.None);

        // Assert
        var entry = test.Agent.Timeline.Entries[^1];
        Assert.Contains("too long for the model", entry.Text);
        Assert.Contains("start a new conversation", entry.Text);
        Assert.Equal(ServiceStatus.Error, test.Agent.Status);
    }

    [Fact]
    public async Task WhenAResponsesDeploymentDoesNotSupportTheApi_ThenTheErrorPointsToChatCompletions()
    {
        // Arrange
        await using var test = await StartAsync((_, provider) =>
        {
            provider.Api = OpenAiApi.Responses;
            provider.Handler = OpenAiStubHandler.Error(HttpStatusCode.BadRequest, OpenAiStubHandler.ErrorBody("Model not supported"));
        });

        // Act
        await test.Agent.SendMessageAsync("hello", CancellationToken.None);

        // Assert
        Assert.Contains("Set the API of the provider to Chat Completions", test.Agent.Timeline.Entries[^1].Text);
        Assert.Equal(ServiceStatus.Unavailable, test.Agent.Status);
    }

    [Fact]
    public async Task WhenAResponsesModelDoesNotSupportEncryptedContent_ThenTheErrorPointsToChatCompletions()
    {
        // Arrange
        await using var test = await StartAsync((_, provider) =>
        {
            provider.Api = OpenAiApi.Responses;
            provider.Handler = OpenAiStubHandler.Error(
                HttpStatusCode.BadRequest, OpenAiStubHandler.ErrorBody("Encrypted content is not supported with this model."));
        });

        // Act
        await test.Agent.SendMessageAsync("hello", CancellationToken.None);

        // Assert
        Assert.Contains("does not support the Responses API options", test.Agent.Timeline.Entries[^1].Text);
        Assert.Contains("Set the API of the provider to Chat Completions", test.Agent.Timeline.Entries[^1].Text);
        Assert.Equal(ServiceStatus.Unavailable, test.Agent.Status);
    }

    [Fact]
    public async Task WhenAChatCompletionsDeploymentReportsAnUnsupportedModel_ThenTheFailureIsTransient()
    {
        // Arrange
        await using var test = await StartAsync((agent, provider) =>
            provider.Handler = OpenAiStubHandler.Error(HttpStatusCode.BadRequest, OpenAiStubHandler.ErrorBody("Model not supported")));

        // Act
        await test.Agent.SendMessageAsync("hello", CancellationToken.None);

        // Assert
        Assert.Equal("The endpoint failed: Model not supported (400)", test.Agent.Timeline.Entries[^1].Text);
        Assert.Equal(ServiceStatus.Error, test.Agent.Status);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task WhenTheEndpointCannotBeReached_ThenTheFailureNamesTheEndpoint(int maxRetries)
    {
        // Arrange
        await using var test = await StartAsync((_, provider) =>
        {
            provider.Endpoint = LocalEndpoint;
            provider.MaxRetries = maxRetries;
            provider.Handler = OpenAiStubHandler.Throws(new HttpRequestException("Connection refused (localhost:11434)"));
        });

        // Act
        await test.Agent.SendMessageAsync("hello", CancellationToken.None);

        // Assert
        var entry = test.Agent.Timeline.Entries[^1];
        Assert.Equal($"The endpoint {LocalEndpoint} could not be reached: Connection refused (localhost:11434)", entry.Text);
        Assert.Equal(ServiceStatus.Error, test.Agent.Status);
    }

    [Fact]
    public async Task WhenNoKeyIsSetAndTheEndpointRejectsTheRequest_ThenTheErrorAsksForAKey()
    {
        // Arrange
        await using var test = await StartAsync((_, provider) =>
        {
            provider.ApiKey = null;
            provider.Handler = OpenAiStubHandler.Error(HttpStatusCode.Unauthorized, OpenAiStubHandler.ErrorBody("You didn't provide an API key."));
        });

        // Act
        await test.Agent.SendMessageAsync("hello", CancellationToken.None);

        // Assert
        Assert.Equal("The endpoint requires an API key.", test.Agent.Timeline.Entries[^1].Text);
        Assert.Equal(ServiceStatus.Unavailable, test.Agent.Status);
    }

    [Theory]
    [InlineData("registry.ollama.ai/library/gemma2:2b does not support tools", "does not support tool calls")]
    [InlineData("Unsupported parameter: 'reasoning_effort' is not supported with this model.", "Set the effort of the agent to Default")]
    [InlineData("Unsupported parameter: 'reasoning.effort' is not supported with this model.", "Set the effort of the agent to Default")]
    public async Task WhenTheModelCannotHandleTheRequest_ThenTheAgentIsUnavailableWithAHint(string message, string expectedText)
    {
        // Arrange
        await using var test = await StartAsync((agent, provider) =>
            provider.Handler = OpenAiStubHandler.Error(HttpStatusCode.BadRequest, OpenAiStubHandler.ErrorBody(message)));

        // Act
        await test.Agent.SendMessageAsync("hello", CancellationToken.None);

        // Assert
        Assert.Contains(expectedText, test.Agent.Timeline.Entries[^1].Text);
        Assert.Equal(ServiceStatus.Unavailable, test.Agent.Status);
    }

    [Theory]
    [InlineData(typeof(TaskCanceledException), 0, 1)]
    [InlineData(typeof(TaskCanceledException), 1, 2)]
    [InlineData(typeof(TimeoutException), 0, 1)]
    [InlineData(typeof(TimeoutException), 1, 1)]
    public async Task WhenTheEndpointTimesOutOnEveryAttempt_ThenTheTurnDidNotAnswerInTime(Type exceptionType, int maxRetries, int expectedRequests)
    {
        // Arrange
        await using var test = await StartAsync((_, provider) =>
        {
            provider.MaxRetries = maxRetries;
            provider.Handler = OpenAiStubHandler.Throws((Exception)Activator.CreateInstance(exceptionType, "The request timed out.")!);
        });

        // Act
        await test.Agent.SendMessageAsync("hello", CancellationToken.None);

        // Assert
        Assert.Equal("The OpenAI-compatible API did not answer in time.", test.Agent.Timeline.Entries[^1].Text);
        Assert.Equal(ServiceStatus.Error, test.Agent.Status);
        Assert.Equal(expectedRequests, test.Provider.Handler.Requests.Count);
    }

    [Fact]
    public async Task WhenTheCallerCancelsDuringARetry_ThenTheCancellationIsRecordedAndNotAFailure()
    {
        // Arrange - the SDK reports the failed first attempt and the cancelled retry together.
        using var cancellation = new CancellationTokenSource();
        await using var test = await StartAsync((_, provider) =>
        {
            provider.MaxRetries = 1;
            provider.Handler = OpenAiStubHandler.Sequence(
                () => throw new HttpRequestException("Connection refused (localhost:11434)"),
                () =>
                {
                    cancellation.Cancel();
                    throw new OperationCanceledException(cancellation.Token);
                });
        });

        // Act
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => test.Agent.SendMessageAsync("hello", cancellation.Token));

        // Assert
        Assert.Equal(2, test.Provider.Handler.Requests.Count);
        Assert.Equal(
            [AgentTimelineEntryKind.User, AgentTimelineEntryKind.Error],
            test.Agent.Timeline.Entries.Select(entry => entry.Kind));
        Assert.Equal(LlmAgent.CancelledText, test.Agent.Timeline.Entries[^1].Text);
        Assert.Equal(ServiceStatus.Running, test.Agent.Status);
    }

    [Fact]
    public async Task WhenTheStreamBreaks_ThenTheTurnFailsAsTransient()
    {
        // Arrange
        await using var test = await StartAsync((agent, provider) =>
            provider.Handler = OpenAiStubHandler.BreaksAfter("data: {\"id\":\"c1\",\"object\":\"chat.completion.chunk\",\"created\":1,\"model\":\"m\",\"choices\":[{\"index\":0,\"delta\":{\"content\":\"Hi\"},\"finish_reason\":null}]}\n\n"));

        // Act
        await test.Agent.SendMessageAsync("hello", CancellationToken.None);

        // Assert
        Assert.Equal("The endpoint failed while answering: The response ended prematurely.", test.Agent.Timeline.Entries[^1].Text);
        Assert.Equal(ServiceStatus.Error, test.Agent.Status);
    }
}
