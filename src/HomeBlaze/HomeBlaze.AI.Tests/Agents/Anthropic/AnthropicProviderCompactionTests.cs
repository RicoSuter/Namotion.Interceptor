using HomeBlaze.AI.Agents;
using Microsoft.Extensions.AI;
using Namotion.Interceptor.Testing;
using Xunit;
using static HomeBlaze.AI.Tests.Agents.Anthropic.AnthropicProviderTests;

namespace HomeBlaze.AI.Tests.Agents.Anthropic;

public class AnthropicProviderCompactionTests
{
    [Fact]
    public async Task WhenTheInputExceedsTheHistoryBudget_ThenTheOlderHalfIsSummarizedAndPersisted()
    {
        // Arrange
        await using var test = await StartAsync((agent, provider) =>
        {
            provider.HistoryTokenBudget = 1000;
            provider.MaxTokens = 20000;
        });
        await test.Agent.SendMessageAsync("first", CancellationToken.None);
        test.Provider.Client.Respond = (_, _) => [new ChatResponseUpdate(ChatRole.Assistant, "Hello again"), Usage(5000)];

        // Act
        await test.Agent.SendMessageAsync("second", CancellationToken.None);
        await test.Agent.WaitForTurnGateAsync();

        // Assert
        var options = Assert.Single(test.Provider.Client.SummaryOptions);
        Assert.Equal("claude-sonnet-5", options!.ModelId);
        Assert.Equal(4096, options.MaxOutputTokens);
        Assert.Equal(ReasoningEffort.Low, options.Reasoning?.Effort);
        var session = await File.ReadAllTextAsync(SessionPath(test));
        Assert.Contains("\"summary\":\"summary\"", session);
        Assert.DoesNotContain("\"first\"", session);
        Assert.Equal("Hello again", test.Agent.Timeline.Entries[^1].Text);
        Assert.Equal(5000, test.Agent.Timeline.Entries[^1].Usage!.InputTokens);
    }

    [Fact]
    public async Task WhenTheHistoryIsSummarized_ThenTheAnswerIsAlreadyInTheTimelineAndTheAgentIsNotBusy()
    {
        // Arrange
        await using var test = await StartAsync((agent, provider) => provider.HistoryTokenBudget = 1000);
        await test.Agent.SendMessageAsync("first", CancellationToken.None);
        test.Provider.Client.Respond = (_, _) => [new ChatResponseUpdate(ChatRole.Assistant, "Hello again"), Usage(5000)];
        string? lastEntryWhileSummarizing = null;
        bool? isBusyWhileSummarizing = null;
        test.Provider.Client.Summarize = () =>
        {
            lastEntryWhileSummarizing = test.Agent.Timeline.Entries[^1].Text;
            isBusyWhileSummarizing = test.Agent.IsBusy;
            return "summary";
        };

        // Act
        await test.Agent.SendMessageAsync("second", CancellationToken.None);
        await test.Agent.WaitForTurnGateAsync();

        // Assert
        Assert.Equal("Hello again", lastEntryWhileSummarizing);
        Assert.False(isBusyWhileSummarizing);
        Assert.Contains("\"summary\":\"summary\"", await File.ReadAllTextAsync(SessionPath(test)));
    }

    [Fact]
    public async Task WhenSummarizingTakesLongerThanTheTurnTimeout_ThenTheSummaryIsStillSaved()
    {
        // Arrange
        var time = new ManualTimeProvider(new DateTimeOffset(2026, 10, 10, 12, 0, 0, TimeSpan.Zero));
        await using var test = await StartAsync(
            (agent, provider) =>
            {
                provider.HistoryTokenBudget = 1000;
                agent.TurnTimeout = TimeSpan.FromMinutes(5);
            },
            timeProvider: time);
        await test.Agent.SendMessageAsync("first", CancellationToken.None);
        test.Provider.Client.Respond = (_, _) => [new ChatResponseUpdate(ChatRole.Assistant, "Hello again"), Usage(5000)];
        test.Provider.Client.Summarize = () =>
        {
            time.Advance(TimeSpan.FromMinutes(10));
            return "summary";
        };

        // Act
        await test.Agent.SendMessageAsync("second", CancellationToken.None);
        await test.Agent.WaitForTurnGateAsync();

        // Assert
        Assert.Equal("Hello again", test.Agent.Timeline.Entries[^1].Text);
        Assert.Contains("\"summary\":\"summary\"", await File.ReadAllTextAsync(SessionPath(test)));
    }

    [Fact]
    public async Task WhenTheHistoryWasSummarized_ThenTheNextTurnReportsTheUsageOfTheSummary()
    {
        // Arrange
        await using var test = await StartAsync((agent, provider) => provider.HistoryTokenBudget = 1000);
        await test.Agent.SendMessageAsync("first", CancellationToken.None);
        test.Provider.Client.Respond = (_, _) => [new ChatResponseUpdate(ChatRole.Assistant, "Hello again"), Usage(5000)];
        test.Provider.Client.SummaryUsage = new UsageDetails { InputTokenCount = 300, OutputTokenCount = 40 };
        await test.Agent.SendMessageAsync("second", CancellationToken.None);

        // Act
        await test.Agent.SendMessageAsync("third", CancellationToken.None);
        await test.Agent.WaitForTurnGateAsync();

        // Assert
        Assert.Single(test.Provider.Client.SummaryOptions);
        var entries = test.Agent.Timeline.Entries.Where(entry => entry.Kind == AgentTimelineEntryKind.Assistant).ToList();
        Assert.Equal(5000, entries[^2].Usage!.InputTokens);
        Assert.Equal(5300, entries[^1].Usage!.InputTokens);
        Assert.Equal(50, entries[^1].Usage!.OutputTokens);
    }

    [Fact]
    public async Task WhenACompactionCouldNotGetBelowTheBudget_ThenTheNextTurnDoesNotSummarizeAgain()
    {
        // Arrange
        await using var test = await StartAsync((agent, provider) =>
        {
            provider.HistoryTokenBudget = 1000;
            provider.Client.Respond = (_, _) => [new ChatResponseUpdate(ChatRole.Assistant, "Hello"), Usage(5000)];
        });
        await test.Agent.SendMessageAsync("first", CancellationToken.None);
        await test.Agent.SendMessageAsync("second", CancellationToken.None);

        // Act
        await test.Agent.SendMessageAsync("third", CancellationToken.None);
        await test.Agent.WaitForTurnGateAsync();

        // Assert
        Assert.Single(test.Provider.Client.SummaryOptions);
        Assert.Equal("Hello", test.Agent.Timeline.Entries[^1].Text);
    }

    [Fact]
    public async Task WhenACompactionHadToKeepALargeExchange_ThenTheNextTurnSummarizesItAlthoughItStaysOverTheBudget()
    {
        // Arrange
        var largeAnswer = new string('x', 4000);
        await using var test = await StartAsync((agent, provider) =>
        {
            provider.HistoryTokenBudget = 1000;
            provider.Client.Respond = (messages, _) =>
                [new ChatResponseUpdate(ChatRole.Assistant, messages[^1].Text == "second" ? largeAnswer : "Hello"), Usage(5000)];
        });
        await test.Agent.SendMessageAsync("first", CancellationToken.None);
        await test.Agent.SendMessageAsync("second", CancellationToken.None);

        // Act
        await test.Agent.SendMessageAsync("third", CancellationToken.None);
        await test.Agent.WaitForTurnGateAsync();

        // Assert
        Assert.Equal(2, test.Provider.Client.SummaryOptions.Count);
        Assert.DoesNotContain(largeAnswer, await File.ReadAllTextAsync(SessionPath(test)));
    }

    [Fact]
    public async Task WhenTheMessageIsCancelledAfterItsAnswer_ThenTheSummaryIsStillSaved()
    {
        // Arrange
        await using var test = await StartAsync((agent, provider) => provider.HistoryTokenBudget = 1000);
        await test.Agent.SendMessageAsync("first", CancellationToken.None);
        using var cancellation = new CancellationTokenSource();
        test.Provider.Client.Respond = (_, _) => [new ChatResponseUpdate(ChatRole.Assistant, "Hello again"), Usage(5000)];
        test.Provider.Client.Summarize = () =>
        {
            cancellation.Cancel();
            return "summary";
        };

        // Act
        await test.Agent.SendMessageAsync("second", cancellation.Token);
        await test.Agent.WaitForTurnGateAsync();

        // Assert
        Assert.Single(test.Provider.Client.SummaryOptions);
        Assert.Equal("Hello again", test.Agent.Timeline.Entries[^1].Text);
        Assert.Contains("\"summary\":\"summary\"", await File.ReadAllTextAsync(SessionPath(test)));
    }

    [Fact]
    public async Task WhenTheAgentStopsWhileSummarizing_ThenTheAnswerReachesTheTimelineAndTheHistoryIsKept()
    {
        // Arrange
        await using var test = await StartAsync((agent, provider) => provider.HistoryTokenBudget = 1000);
        await test.Agent.SendMessageAsync("first", CancellationToken.None);
        var summarizing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        test.ReleaseOnDispose(release);
        test.Provider.Client.Respond = (_, _) => [new ChatResponseUpdate(ChatRole.Assistant, "Hello again"), Usage(5000)];
        test.Provider.Client.Summarize = () =>
        {
            summarizing.TrySetResult();
            release.Task.Wait();
            return "summary";
        };
        await test.Agent.SendMessageAsync("second", CancellationToken.None);
        await summarizing.Task.WaitAsync(TestTimeouts.Default);

        // Act
        var stop = test.StopAgentAsync();
        release.SetResult();
        await stop;

        // Assert
        Assert.Equal("Hello again", test.Agent.Timeline.Entries[^1].Text);
        var session = await File.ReadAllTextAsync(SessionPath(test));
        Assert.DoesNotContain("\"summary\":\"summary\"", session);
        Assert.Contains("\"second\"", session);
    }

    [Fact]
    public async Task WhenSummarizingFails_ThenTheTurnSucceedsTheHistoryIsKeptAndTheNextTurnDoesNotSummarizeAgain()
    {
        // Arrange
        await using var test = await StartAsync((agent, provider) => provider.HistoryTokenBudget = 1000);
        await test.Agent.SendMessageAsync("first", CancellationToken.None);
        test.Provider.Client.Respond = (_, _) => [new ChatResponseUpdate(ChatRole.Assistant, "Hello again"), Usage(5000)];
        test.Provider.Client.Summarize = () => throw new HttpRequestException("summary failed");

        // Act
        await test.Agent.SendMessageAsync("second", CancellationToken.None);
        await test.Agent.SendMessageAsync("third", CancellationToken.None);
        await test.Agent.WaitForTurnGateAsync();

        // Assert
        Assert.Single(test.Provider.Client.SummaryOptions);
        Assert.Equal(
            [AgentTimelineEntryKind.Assistant, AgentTimelineEntryKind.Assistant],
            test.Agent.Timeline.Entries.Where(entry => entry.Text == "Hello again").Select(entry => entry.Kind));
        var session = await File.ReadAllTextAsync(SessionPath(test));
        Assert.Contains("\"first\"", session);
        Assert.Contains("\"second\"", session);
    }

    [Fact]
    public async Task WhenSummarizingALargeOlderExchangeFails_ThenTheNextTurnDoesNotSummarizeAgain()
    {
        // Arrange
        var largeAnswer = new string('x', 4000);
        await using var test = await StartAsync((agent, provider) =>
        {
            provider.HistoryTokenBudget = 1000;
            provider.Client.Respond = (messages, _) =>
                [new ChatResponseUpdate(ChatRole.Assistant, messages[^1].Text == "second" ? largeAnswer : "Hello"), Usage(5000)];
        });
        await test.Agent.SendMessageAsync("first", CancellationToken.None);
        await test.Agent.SendMessageAsync("second", CancellationToken.None);
        await test.Agent.WaitForTurnGateAsync();
        test.Provider.Client.Summarize = () => throw new HttpRequestException("summary failed");
        await test.Agent.SendMessageAsync("third", CancellationToken.None);

        // Act
        await test.Agent.SendMessageAsync("fourth", CancellationToken.None);
        await test.Agent.WaitForTurnGateAsync();

        // Assert
        Assert.Equal(2, test.Provider.Client.SummaryOptions.Count);
        Assert.Contains(largeAnswer, await File.ReadAllTextAsync(SessionPath(test)));
    }
}
