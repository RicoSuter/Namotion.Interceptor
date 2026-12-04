using HomeBlaze.AI.Agents;
using HomeBlaze.AI.Agents.OpenAi;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using Xunit.Abstractions;

namespace HomeBlaze.AI.Tests.Agents.OpenAi;

/// <summary>
/// Runs one turn against a real OpenAI-compatible endpoint, which may spend a small amount of API credits.
/// </summary>
[Trait("Category", "Integration")]
public class OpenAiAgentIntegrationTests
{
    private readonly ITestOutputHelper _output;

    public OpenAiAgentIntegrationTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [OpenAiApiFact]
    public async Task WhenAskingForAPropertyValue_ThenTheEndpointCallsTheToolAndAnswers()
    {
        // Arrange
        await using var test = await AgentTestContext<OpenAiAgent>.StartAsync(
            services => new OpenAiAgent(services, NullLogger<OpenAiAgent>.Instance),
            agent =>
            {
                agent.Endpoint = Environment.GetEnvironmentVariable(OpenAiApiFactAttribute.EndpointVariable);
                agent.ApiKey = Environment.GetEnvironmentVariable(OpenAiApiFactAttribute.ApiKeyVariable);
                agent.Model = Environment.GetEnvironmentVariable(OpenAiApiFactAttribute.ModelVariable);
                agent.Api = Environment.GetEnvironmentVariable(OpenAiApiFactAttribute.ApiVariable) == "Responses" ? OpenAiApi.Responses : OpenAiApi.ChatCompletions;
                agent.AllowedTools = ["get_property"];
                agent.Instructions = "Answer with the numeric value only.";
            });
        test.Root.Temperature = 21.5m;

        // Act
        await test.Agent.SendMessageAsync("What is the value of /Temperature? Use the get_property tool.", CancellationToken.None);

        // Assert
        test.WriteTimeline(_output);

        var reply = test.Agent.Timeline.Entries[^1];
        Assert.Equal(AgentTimelineEntryKind.Assistant, reply.Kind);
        Assert.Contains("21.5", reply.Text);
        Assert.Contains(reply.ToolCalls, call => call.Name == "get_property" && !call.IsError);
    }
}
