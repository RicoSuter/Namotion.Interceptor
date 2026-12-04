using HomeBlaze.AI.Agents;
using Microsoft.Extensions.AI;
using Namotion.Interceptor;
using Xunit;
using static HomeBlaze.AI.Anthropic.Tests.AnthropicProviderTests;

namespace HomeBlaze.AI.Anthropic.Tests;

public class AnthropicProviderStateTests
{
    [Fact]
    public async Task WhenTwoTurnsRun_ThenTheTokenCountersHoldBoth()
    {
        // Arrange
        await using var test = await StartAsync();
        test.Provider.Client.Respond = (_, _) =>
        [
            new ChatResponseUpdate(ChatRole.Assistant, "Hello"),
            new ChatResponseUpdate(ChatRole.Assistant, [new UsageContent(new UsageDetails { InputTokenCount = 120, CachedInputTokenCount = 20, OutputTokenCount = 7 })])
        ];

        // Act
        await test.Agent.SendMessageAsync("first", CancellationToken.None);
        await test.Agent.SendMessageAsync("second", CancellationToken.None);

        // Assert
        Assert.Equal(240, test.Provider.InputTokenCount);
        Assert.Equal(14, test.Provider.OutputTokenCount);
    }

    [Fact]
    public async Task WhenATurnHasTwoModelRequests_ThenTheProviderAndTheAgentCountEachOnce()
    {
        // Arrange
        await using var test = await StartAsync((agent, provider) =>
        {
            agent.AllowedTools = ["get_property"];
            provider.Client.Respond = (messages, _) => messages[^1].Contents.OfType<FunctionResultContent>().Any()
                ? [new ChatResponseUpdate(ChatRole.Assistant, "It is 21.5."), Usage(200)]
                : [new ChatResponseUpdate(ChatRole.Assistant, [new FunctionCallContent("call1", "get_property", new Dictionary<string, object?> { ["path"] = "/Temperature" })]), Usage(100)];
        });

        // Act
        await test.Agent.SendMessageAsync("How warm is it?", CancellationToken.None);

        // Assert
        Assert.Equal(300, test.Provider.InputTokenCount);
        Assert.Equal(20, test.Provider.OutputTokenCount);
        var usage = test.Agent.Timeline.Entries[^1].Usage;
        Assert.NotNull(usage);
        Assert.Equal(300, usage.InputTokens);
        Assert.Equal(20, usage.OutputTokens);
    }

    [Fact]
    public async Task WhenATurnFailsAfterAModelRequest_ThenTheProviderCountsItsTokens()
    {
        // Arrange
        await using var test = await StartAsync((agent, provider) =>
        {
            agent.AllowedTools = ["get_property"];
            provider.Client.Respond = (messages, _) => messages[^1].Contents.OfType<FunctionResultContent>().Any()
                ? throw new InvalidOperationException("The connection was reset.")
                : [new ChatResponseUpdate(ChatRole.Assistant, [new FunctionCallContent("call1", "get_property", new Dictionary<string, object?> { ["path"] = "/Temperature" })]), Usage(100)];
        });

        // Act
        await test.Agent.SendMessageAsync("How warm is it?", CancellationToken.None);

        // Assert
        Assert.Equal(AgentTimelineEntryKind.Error, test.Agent.Timeline.Entries[^1].Kind);
        Assert.Equal(100, test.Provider.InputTokenCount);
        Assert.Equal(10, test.Provider.OutputTokenCount);
    }

    [Fact]
    public async Task WhenTheHistoryIsSummarized_ThenTheProviderCountsTheSummaryOnce()
    {
        // Arrange
        await using var test = await StartAsync((agent, provider) => provider.HistoryTokenBudget = 1000);
        await test.Agent.SendMessageAsync("first", CancellationToken.None);
        test.Provider.Client.Respond = (_, _) => [new ChatResponseUpdate(ChatRole.Assistant, "Hello again"), Usage(5000)];
        test.Provider.Client.SummaryUsage = new UsageDetails { InputTokenCount = 300, OutputTokenCount = 40 };
        await test.Agent.SendMessageAsync("second", CancellationToken.None);
        await test.Agent.WaitForTurnGateAsync();
        var afterSummary = (test.Provider.InputTokenCount, test.Provider.OutputTokenCount);

        // Act: the next turn reports the summary to the agent, which the provider already counted.
        await test.Agent.SendMessageAsync("third", CancellationToken.None);
        await test.Agent.WaitForTurnGateAsync();

        // Assert
        Assert.Single(test.Provider.Client.SummaryOptions);
        Assert.Equal((5300L, 50L), afterSummary);
        Assert.Equal(10_300, test.Provider.InputTokenCount);
        Assert.Equal(60, test.Provider.OutputTokenCount);
    }

    [Fact]
    public async Task WhenAnAgentRunsItsFirstTurn_ThenTheProviderCountsItUntilTheAgentStops()
    {
        // Arrange
        await using var test = await StartAsync();
        var countBeforeTurn = test.Provider.ActiveAgentCount;

        // Act
        await test.Agent.SendMessageAsync("first", CancellationToken.None);
        await test.Agent.SendMessageAsync("second", CancellationToken.None);
        var countAfterTurns = test.Provider.ActiveAgentCount;
        await test.StopAgentAsync();

        // Assert
        Assert.Equal(0, countBeforeTurn);
        Assert.Equal(1, countAfterTurns);
        Assert.Equal(0, test.Provider.ActiveAgentCount);
    }

    [Fact]
    public async Task WhenTheAgentRunsATurnOnAnotherProvider_ThenTheCountMovesToIt()
    {
        // Arrange
        await using var test = await StartAsync();
        await test.Agent.SendMessageAsync("first", CancellationToken.None);
        var other = new TestableAnthropicProvider { ApiKey = ApiKey };
        test.Root.Children = new Dictionary<string, IInterceptorSubject>(test.Root.Children) { ["Other"] = other };

        // Act
        test.Agent.ProviderPath = "/Other";
        await test.Agent.SendMessageAsync("second", CancellationToken.None);

        // Assert
        Assert.Equal(0, test.Provider.ActiveAgentCount);
        Assert.Equal(1, other.ActiveAgentCount);
    }
}
