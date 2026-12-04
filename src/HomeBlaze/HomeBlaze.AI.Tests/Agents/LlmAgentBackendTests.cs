using HomeBlaze.Abstractions;
using HomeBlaze.AI.Agents;
using Microsoft.Extensions.Hosting;
using Namotion.Interceptor;
using Namotion.Interceptor.Testing;
using Xunit;

namespace HomeBlaze.AI.Tests.Agents;

public class LlmAgentBackendTests
{
    private static Task<AgentTestContext<FakeProvider>> StartAsync(Action<LlmAgent, FakeProvider>? configure = null, TimeProvider? timeProvider = null) =>
        AgentTestContext.StartAsync(configure ?? ((_, _) => { }), timeProvider: timeProvider);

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
        Assert.Equal(1, test.Provider.CreatedBackendCount);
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
        Assert.Equal(2, test.Provider.CreatedBackendCount);
    }

    [Fact]
    public async Task WhenASessionFileOfAnotherKindExists_ThenItIsDeletedWithADividerAndTheUsageIsCleared()
    {
        // Arrange
        await using var test = await StartAsync();
        var otherKindPath = test.GetDataFilePath(AgentStorage.GetSessionSuffix("claude-cli"));
        await WriteDataFileAsync(otherKindPath);
        test.Provider.Handler = (_, _, _) => Task.FromResult(
            new AgentTurnResult("[quiet] ok", null, new AgentRateLimit("allowed", 0.5, null, 0.25, null)));
        await test.RunNowAndWaitAsync();
        await test.RestartAgentAsync();
        test.Provider.Handler = (_, _, _) => Task.FromResult(new AgentTurnResult("[quiet] ok", null, null));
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
        test.Provider.Handler = async (_, _, _) =>
        {
            turnStarted.TrySetResult();
            await release.Task;
            throw new AgentTurnException(AgentFailureKind.Configuration, "Set the API key of the provider.");
        };

        // Act
        test.Agent.RunNow();
        await turnStarted.Task;
        test.Provider.RaiseConfigurationChanged();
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
        test.Provider.Handler = (_, _, _) => throw new AgentTurnException(AgentFailureKind.Configuration, "Set the API key of the provider.");
        test.Agent.RunNow();
        await test.WaitUntilTurnEndedAsync(ServiceStatus.Unavailable);

        // Act
        test.Provider.RaiseConfigurationChanged();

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
        Assert.Equal(0, test.Provider.ResetCount);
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
        Assert.Equal(1, test.Provider.ResetCount);
    }

    [Fact]
    public async Task WhenATurnRuns_ThenItsRequestCarriesTheToolBudgetAndModelRoundLimit()
    {
        // Arrange
        await using var test = await StartAsync((agent, _) => agent.MaxToolCallsPerTurn = 7);

        // Act
        await test.RunNowAndWaitAsync();

        // Assert
        var request = Assert.Single(test.Provider.Requests);
        Assert.Equal(7, request.Tools.MaxToolCalls);
        Assert.Equal(17, request.Tools.ModelRoundLimit);
    }

    [Fact]
    public async Task WhenCreatingTheBackendTakesLongerThanTheTurnTimeout_ThenTheTurnStillRuns()
    {
        // Arrange
        var time = new ManualTimeProvider(new DateTimeOffset(2026, 10, 10, 12, 0, 0, TimeSpan.Zero));
        var creating = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finishCreating = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var test = await StartAsync(
            (agent, provider) =>
            {
                agent.TurnTimeout = TimeSpan.FromMinutes(5);
                provider.CreatingBackendHandler = async (_, _) =>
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
        await using var test = await StartAsync((agent, provider) => provider.Handler = async (_, _, _) =>
        {
            // Ignores cancellation, so the first run outlives its stop.
            await release.Task;
            return new AgentTurnResult("[quiet] ok", null, null);
        });
        test.ReleaseOnDispose(release);
        test.Agent.RunNow();
        // In the handler that ignores cancellation: IsBusy is set before the request reaches the handler, so the handler may not hold the turn yet.
        await AsyncTestHelpers.WaitUntilAsync(() => test.Provider.Requests.Count == 1);
        var staleRun = test.Agent.ExecuteTask!;
        await StopWithoutWaitingAsync(test.Agent);
        await ((IHostedService)test.Agent).StartAsync(CancellationToken.None);
        release.SetResult();
        await AsyncTestHelpers.WaitUntilAsync(() => test.Agent is { Status: ServiceStatus.Running, StatusMessage: "Idle" });
        await test.RunNowAndWaitAsync();
        var createdAfterRestart = test.Provider.CreatedBackendCount;

        // Act
        await staleRun;
        await test.RunNowAndWaitAsync();

        // Assert
        Assert.Equal(2, createdAfterRestart);
        Assert.Equal(createdAfterRestart, test.Provider.CreatedBackendCount);
    }

    [Fact]
    public async Task WhenTheProviderPathIsEmpty_ThenTheTurnFailsAsAConfigurationFailure()
    {
        // Arrange
        await using var test = await StartAsync((agent, _) => agent.ProviderPath = null);

        // Act
        test.Agent.RunNow();
        await test.WaitUntilTurnEndedAsync(ServiceStatus.Unavailable);

        // Assert
        Assert.Equal("Set the provider of the agent.", test.Agent.StatusMessage);
        Assert.Equal(0, test.Provider.CreatedBackendCount);
    }

    [Fact]
    public async Task WhenNothingIsAtTheProviderPath_ThenTheTurnFailsTransientlyWithThePath()
    {
        // Arrange
        await using var test = await StartAsync((agent, _) => agent.ProviderPath = "/Missing");

        // Act
        test.Agent.RunNow();
        await test.WaitUntilTurnEndedAsync(ServiceStatus.Error);

        // Assert
        Assert.Equal("No provider at /Missing.", test.Agent.StatusMessage);
    }

    [Fact]
    public async Task WhenTheProviderPathIsNotAProvider_ThenTheTurnFailsTransientlyWithThePath()
    {
        // Arrange: the root is a subject but not a provider.
        await using var test = await StartAsync((agent, _) => agent.ProviderPath = "/");

        // Act
        test.Agent.RunNow();
        await test.WaitUntilTurnEndedAsync(ServiceStatus.Error);

        // Assert
        Assert.Equal("/ is not an LLM provider.", test.Agent.StatusMessage);
    }

    [Fact]
    public async Task WhenAProviderIsAttachedAtAPathThatDidNotResolve_ThenTheNextRunUsesIt()
    {
        // Arrange
        await using var test = await StartAsync((agent, _) => agent.ProviderPath = "/Later");
        test.Agent.RunNow();
        await test.WaitUntilTurnEndedAsync(ServiceStatus.Error);
        var later = new FakeProvider();

        // Act
        test.Root.Children = new Dictionary<string, IInterceptorSubject>(test.Root.Children) { ["Later"] = later };
        await test.RunNowAndWaitAsync();

        // Assert
        Assert.Equal(1, later.CreatedBackendCount);
        Assert.Single(later.Requests);
        Assert.Equal(ServiceStatus.Running, test.Agent.Status);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("/Missing", false)]
    [InlineData("/", false)]
    [InlineData(AgentTestContext.ProviderPath, true)]
    public async Task WhenTheProviderIsRequested_ThenOnlyAPathOfAProviderReturnsIt(string? providerPath, bool expectsProvider)
    {
        // Arrange
        await using var test = await StartAsync((agent, _) => agent.ProviderPath = providerPath);

        // Act
        var provider = test.Agent.GetProvider();
        var providerOfPath = test.Agent.GetProvider(providerPath);

        // Assert
        Assert.Equal(expectsProvider ? test.Provider : null, provider);
        Assert.Equal(expectsProvider ? test.Provider : null, providerOfPath);
    }

    [Fact]
    public async Task WhenAPathBeingEditedIsResolved_ThenSurroundingWhitespaceIsIgnoredAsWhenItIsSaved()
    {
        // Arrange
        await using var test = await StartAsync((agent, _) => agent.ProviderPath = null);

        // Act
        var provider = test.Agent.GetProvider(" " + AgentTestContext.ProviderPath + " ");

        // Assert
        Assert.Same(test.Provider, provider);
    }

    [Fact]
    public async Task WhenTheProviderIsReplacedByAnotherInstanceOfTheSameKind_ThenANewBackendKeepsTheSession()
    {
        // Arrange
        await using var test = await StartAsync();
        await test.RunNowAndWaitAsync();
        var sessionPath = test.GetDataFilePath(AgentStorage.GetSessionSuffix("fake"));
        await WriteDataFileAsync(sessionPath);
        var replacement = new FakeProvider();

        // Act
        test.Root.Children = new Dictionary<string, IInterceptorSubject> { ["Agent"] = test.Agent, ["Provider"] = replacement };
        await test.RunNowAndWaitAsync();

        // Assert
        Assert.Equal(1, replacement.CreatedBackendCount);
        Assert.Single(replacement.Requests);
        Assert.Single(test.Provider.Requests);
        Assert.True(File.Exists(sessionPath));
        Assert.DoesNotContain(test.Agent.Timeline.Entries, entry => entry is { Text: "Provider changed" });
    }

    [Fact]
    public async Task WhenTheProviderChangesToAnotherKind_ThenTheSessionResetsWithADivider()
    {
        // Arrange
        await using var test = await StartAsync();
        await test.RunNowAndWaitAsync();
        var oldSessionPath = test.GetDataFilePath(AgentStorage.GetSessionSuffix("fake"));
        await WriteDataFileAsync(oldSessionPath);
        var other = new FakeProvider { SessionKind = "other" };

        // Act
        test.Root.Children = new Dictionary<string, IInterceptorSubject> { ["Agent"] = test.Agent, ["Provider"] = other };
        await test.RunNowAndWaitAsync();

        // Assert
        Assert.False(File.Exists(oldSessionPath));
        Assert.Contains(test.Agent.Timeline.Entries, entry => entry is { Kind: AgentTimelineEntryKind.Divider, Text: "Provider changed" });
    }

    [Fact]
    public async Task WhenTheProviderChangesToAnotherKindWithoutASessionFile_ThenTheNextTurnClearsTheUsage()
    {
        // Arrange: background runs write no session file.
        await using var test = await StartAsync((_, provider) => provider.Handler = (_, _, _) => Task.FromResult(
            new AgentTurnResult("[quiet] ok", null, new AgentRateLimit("allowed", 0.5, null, 0.25, null))));
        await test.RunNowAndWaitAsync();
        Assert.Equal(0.5, test.Agent.FiveHourUsage);
        var other = new FakeProvider { SessionKind = "other" };

        // Act
        test.Root.Children = new Dictionary<string, IInterceptorSubject> { ["Agent"] = test.Agent, ["Provider"] = other };
        await test.RunNowAndWaitAsync();

        // Assert
        Assert.Null(test.Agent.FiveHourUsage);
        Assert.Null(test.Agent.SevenDayUsage);
        Assert.DoesNotContain(test.Agent.Timeline.Entries, entry => entry is { Text: "Provider changed" });
    }

    [Fact]
    public async Task WhenCreatingTheBackendFails_ThenTheAgentIsNotSubscribedToTheProvider()
    {
        // Arrange
        bool? subscribedWhileCreating = null;
        await using var test = await StartAsync((_, provider) => provider.CreatingBackendHandler = (_, _) =>
        {
            subscribedWhileCreating = provider.HasConfigurationChangedHandler;
            throw new InvalidOperationException("The session could not be loaded.");
        });

        // Act
        test.Agent.RunNow();
        await test.WaitUntilTurnEndedAsync(ServiceStatus.Error);

        // Assert
        Assert.True(subscribedWhileCreating);
        Assert.False(test.Provider.HasConfigurationChangedHandler);
    }

    [Fact]
    public async Task WhenTheProviderPathStopsResolving_ThenTheAgentUnsubscribesFromTheOldProvider()
    {
        // Arrange
        await using var test = await StartAsync();
        await test.RunNowAndWaitAsync();
        Assert.True(test.Provider.HasConfigurationChangedHandler);
        test.Agent.ProviderPath = "/Missing";

        // Act
        test.Agent.RunNow();
        await test.WaitUntilTurnEndedAsync(ServiceStatus.Error);

        // Assert
        Assert.False(test.Provider.HasConfigurationChangedHandler);
    }

    [Fact]
    public async Task WhenTheAgentSetsNoModel_ThenTheRequestHasNoModelForTheBackendToDefault()
    {
        // Arrange
        await using var test = await StartAsync((agent, _) => agent.Model = null);
        test.Provider.Model = "provider-model";

        // Act
        await test.RunNowAndWaitAsync();

        // Assert
        Assert.Null(Assert.Single(test.Provider.Requests).Model);
    }

    [Fact]
    public async Task WhenTheProviderSupportsWebSearch_ThenAnAllowedWebSearchIsInTheTurnRequest()
    {
        // Arrange
        await using var test = await StartAsync(
            (agent, _) => agent.AllowedTools = [.. agent.AllowedTools, AgentBackendTool.WebSearch.Name]);
        test.Provider.SupportedBackendTools = [AgentBackendTool.WebSearch];

        // Act
        await test.RunNowAndWaitAsync();

        // Assert
        Assert.Contains(AgentBackendTool.WebSearch.Name, Assert.Single(test.Provider.Requests).BackendTools);
    }

    private static async Task StopWithoutWaitingAsync(LlmAgent agent)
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
