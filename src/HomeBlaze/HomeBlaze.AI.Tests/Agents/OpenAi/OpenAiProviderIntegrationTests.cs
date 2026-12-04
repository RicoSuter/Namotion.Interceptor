using HomeBlaze.AI.Agents;
using HomeBlaze.AI.Agents.OpenAi;
using Xunit;
using Xunit.Abstractions;

namespace HomeBlaze.AI.Tests.Agents.OpenAi;

/// <summary>
/// Runs one turn against a real OpenAI-compatible endpoint, which may spend a small amount of API credits.
/// </summary>
[Trait("Category", "Integration")]
public class OpenAiProviderIntegrationTests
{
    private readonly ITestOutputHelper _output;

    public OpenAiProviderIntegrationTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [OpenAiApiFact]
    public async Task WhenAskingForAPropertyValue_ThenTheEndpointCallsTheToolAndAnswers()
    {
        // Arrange
        var provider = new OpenAiProvider
        {
            Endpoint = Environment.GetEnvironmentVariable(OpenAiApiFactAttribute.EndpointVariable),
            ApiKey = Environment.GetEnvironmentVariable(OpenAiApiFactAttribute.ApiKeyVariable),
            Api = Environment.GetEnvironmentVariable(OpenAiApiFactAttribute.ApiVariable) == "Responses" ? OpenAiApi.Responses : OpenAiApi.ChatCompletions
        };
        await using var test = await AgentTestContext.StartAsync(
            provider,
            agent =>
            {
                agent.Model = Environment.GetEnvironmentVariable(OpenAiApiFactAttribute.ModelVariable);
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
