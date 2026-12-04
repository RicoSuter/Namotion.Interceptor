using HomeBlaze.Abstractions;
using HomeBlaze.AI.Agents;
using Microsoft.Extensions.Hosting;
using Namotion.Interceptor.Testing;
using Xunit;

namespace HomeBlaze.AI.Tests.Agents;

public class LlmAgentBackendTests
{
    private static Task<AgentTestContext<FakeAgent>> StartAsync(Action<FakeAgent>? configure = null, TimeProvider? timeProvider = null) =>
        AgentTestContext<FakeAgent>.StartAsync(services => new FakeAgent(services), configure, timeProvider: timeProvider);

    private static async Task WriteDataFileAsync(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, "{}");
    }

    [Fact]
    public async Task WhenTheFirstTurnRuns_ThenTheBackendIsCreatedOnceAndReused()
    {
        // Arrange
        await using var test = await StartAsync();

        // Act
        await test.RunNowAndWaitAsync();
        await test.RunNowAndWaitAsync();

        // Assert
        Assert.Equal(1, test.Agent.Provider.CreatedBackendCount);
    }

    [Fact]
    public async Task WhenTheAgentRestarts_ThenTheNextTurnCreatesANewBackend()
    {
        // Arrange
        await using var test = await StartAsync();
        await test.RunNowAndWaitAsync();

        // Act
        await test.RestartAgentAsync();
        await test.RunNowAndWaitAsync();

        // Assert
        Assert.Equal(2, test.Agent.Provider.CreatedBackendCount);
    }

    [Fact]
    public async Task WhenASessionFileOfAnotherKindExists_ThenItIsDeletedWithADividerAndTheUsageIsCleared()
    {
        // Arrange
        await using var test = await StartAsync();
        var otherKindPath = test.GetDataFilePath(AgentStorage.GetSessionSuffix("claude-cli"));
        await WriteDataFileAsync(otherKindPath);
        test.Agent.Handler = (_, _, _) => Task.FromResult(
            new AgentTurnResult("[quiet] ok", null, new AgentRateLimit("allowed", 0.5, null, 0.25, null)));
        await test.RunNowAndWaitAsync();
        await test.RestartAgentAsync();
        test.Agent.Handler = (_, _, _) => Task.FromResult(new AgentTurnResult("[quiet] ok", null, null));
        await WriteDataFileAsync(otherKindPath);
        Assert.Equal(0.5, test.Agent.FiveHourUsage);

        // Act
        await test.RunNowAndWaitAsync();

        // Assert
        Assert.False(File.Exists(otherKindPath));
        Assert.Contains(test.Agent.Timeline.Entries, entry => entry is { Kind: AgentTimelineEntryKind.Divider, Text: "Provider changed" });
        Assert.Null(test.Agent.FiveHourUsage);
        Assert.Null(test.Agent.SevenDayUsage);
    }

    [Fact]
    public async Task WhenOnlyALegacySessionFileExists_ThenItIsDeletedWithoutADivider()
    {
        // Arrange
        await using var test = await StartAsync();
        var legacyPath = test.GetDataFilePath(AgentStorage.LegacySessionSuffix);
        await WriteDataFileAsync(legacyPath);

        // Act
        await test.RunNowAndWaitAsync();

        // Assert
        Assert.False(File.Exists(legacyPath));
        Assert.DoesNotContain(test.Agent.Timeline.Entries, entry => entry.Kind == AgentTimelineEntryKind.Divider);
    }

    [Fact]
    public async Task WhenASessionFileOfTheProvidersKindExists_ThenItIsKept()
    {
        // Arrange
        await using var test = await StartAsync();
        var sessionPath = test.GetDataFilePath(AgentStorage.GetSessionSuffix("fake"));
        await WriteDataFileAsync(sessionPath);

        // Act
        await test.RunNowAndWaitAsync();

        // Assert
        Assert.True(File.Exists(sessionPath));
        Assert.DoesNotContain(test.Agent.Timeline.Entries, entry => entry.Kind == AgentTimelineEntryKind.Divider);
    }

    [Fact]
    public async Task WhenTheProviderConfigurationChangesDuringATurnThatFailsOnConfiguration_ThenTheAgentBacksOffInsteadOfPausing()
    {
        // Arrange
        var turnStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var test = await StartAsync();
        test.ReleaseOnDispose(release);
        test.Agent.Handler = async (_, _, _) =>
        {
            turnStarted.TrySetResult();
            await release.Task;
            throw new AgentTurnException(AgentFailureKind.Configuration, "Set the API key of the provider.");
        };

        // Act
        test.Agent.RunNow();
        await turnStarted.Task;
        test.Agent.Provider.RaiseConfigurationChanged();
        release.SetResult();
        await test.WaitUntilTurnEndedAsync(ServiceStatus.Error);

        // Assert: a transient failure shows as Error; a configuration pause would show as Unavailable.
        Assert.Equal(ServiceStatus.Error, test.Agent.Status);
        Assert.Equal("Set the API key of the provider.", test.Agent.StatusMessage);
    }

    [Fact]
    public async Task WhenTheProviderConfigurationChangesAfterAConfigurationPause_ThenThePauseIsLifted()
    {
        // Arrange
        await using var test = await StartAsync();
        test.Agent.Handler = (_, _, _) => throw new AgentTurnException(AgentFailureKind.Configuration, "Set the API key of the provider.");
        test.Agent.RunNow();
        await test.WaitUntilTurnEndedAsync(ServiceStatus.Unavailable);

        // Act
        test.Agent.Provider.RaiseConfigurationChanged();

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => test.Agent is { Status: ServiceStatus.Running, StatusMessage: "Idle" });
    }

    [Fact]
    public async Task WhenNewConversationIsStartedWithoutABackend_ThenTheSessionFilesAreDeleted()
    {
        // Arrange
        await using var test = await StartAsync();
        var sessionPath = test.GetDataFilePath(AgentStorage.GetSessionSuffix("fake"));
        await WriteDataFileAsync(sessionPath);

        // Act
        await test.Agent.NewConversationAsync(CancellationToken.None);

        // Assert
        Assert.False(File.Exists(sessionPath));
        Assert.Equal(0, test.Agent.ResetCount);
        Assert.Contains(test.Agent.Timeline.Entries, entry => entry is { Kind: AgentTimelineEntryKind.Divider, Text: "New conversation" });
    }

    [Fact]
    public async Task WhenNewConversationIsStartedWithABackend_ThenTheBackendResetsItsSession()
    {
        // Arrange
        await using var test = await StartAsync();
        await test.RunNowAndWaitAsync();

        // Act
        await test.Agent.NewConversationAsync(CancellationToken.None);

        // Assert
        Assert.Equal(1, test.Agent.ResetCount);
    }

    [Fact]
    public async Task WhenATurnRuns_ThenItsRequestCarriesTheToolBudgetAndModelRoundLimit()
    {
        // Arrange
        await using var test = await StartAsync(agent => agent.MaxToolCallsPerTurn = 7);

        // Act
        await test.RunNowAndWaitAsync();

        // Assert
        var request = Assert.Single(test.Agent.Requests);
        Assert.Equal(7, request.MaxToolCallsPerTurn);
        Assert.Equal(17, request.ModelRoundLimit);
    }

    [Fact]
    public async Task WhenCreatingTheBackendTakesLongerThanTheTurnTimeout_ThenTheTurnStillRuns()
    {
        // Arrange
        var time = new ManualTimeProvider(new DateTimeOffset(2026, 10, 10, 12, 0, 0, TimeSpan.Zero));
        var creating = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finishCreating = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var test = await StartAsync(
            agent =>
            {
                agent.TurnTimeout = TimeSpan.FromMinutes(5);
                agent.Provider.CreatingBackendHandler = async (_, _) =>
                {
                    creating.TrySetResult();
                    await finishCreating.Task;
                };
            },
            time);
        test.ReleaseOnDispose(finishCreating);
        test.Agent.RunNow();
        await creating.Task;

        // Act
        time.Advance(TimeSpan.FromMinutes(10));
        finishCreating.SetResult();
        await AsyncTestHelpers.WaitUntilAsync(() => test.Agent.RunCount == 1 && !test.Agent.IsBusy);

        // Assert
        Assert.Equal(ServiceStatus.Running, test.Agent.Status);
        Assert.Equal(AgentTimelineEntryKind.BackgroundRun, Assert.Single(test.Agent.Timeline.Entries).Kind);
    }

    [Fact]
    public async Task WhenARunOutlivesItsStop_ThenTheRestartedAgentKeepsItsBackend()
    {
        // Arrange
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var test = await StartAsync(agent => agent.Handler = async (_, _, _) =>
        {
            // Ignores cancellation, so the first run outlives its stop.
            await release.Task;
            return new AgentTurnResult("[quiet] ok", null, null);
        });
        test.ReleaseOnDispose(release);
        test.Agent.RunNow();
        await AsyncTestHelpers.WaitUntilAsync(() => test.Agent.IsBusy);
        var staleRun = test.Agent.ExecuteTask!;
        await StopWithoutWaitingAsync(test.Agent);
        await ((IHostedService)test.Agent).StartAsync(CancellationToken.None);
        release.SetResult();
        await AsyncTestHelpers.WaitUntilAsync(() => test.Agent is { Status: ServiceStatus.Running, StatusMessage: "Idle" });
        await test.RunNowAndWaitAsync();
        var createdAfterRestart = test.Agent.Provider.CreatedBackendCount;

        // Act
        await staleRun;
        await test.RunNowAndWaitAsync();

        // Assert
        Assert.Equal(2, createdAfterRestart);
        Assert.Equal(createdAfterRestart, test.Agent.Provider.CreatedBackendCount);
    }

    private static async Task StopWithoutWaitingAsync(LlmAgentBase agent)
    {
        using var expired = new CancellationTokenSource();
        await expired.CancelAsync();
        try
        {
            await ((IHostedService)agent).StopAsync(expired.Token);
        }
        catch (OperationCanceledException)
        {
            // The stop gave up waiting for the turn.
        }
    }
}
