using System.Collections.Concurrent;
using System.Reactive.Concurrency;
using System.Reactive.Linq;
using System.Text.Json;
using HomeBlaze.Abstractions;
using HomeBlaze.AI.Agents;
using Namotion.Interceptor;
using Namotion.Interceptor.Interceptors;
using Namotion.Interceptor.Mcp;
using Namotion.Interceptor.Mcp.Abstractions;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;
using Xunit;

namespace HomeBlaze.AI.Tests.Agents;

/// <summary>Turns, configuration changes, stops, restarts and status reports of an agent that overlap.</summary>
public class LlmAgentConcurrencyTests
{
    private static Task<AgentTestContext<FakeProvider>> StartAsync(Action<LlmAgent, FakeProvider>? configure = null) =>
        AgentTestContext.StartAsync(configure ?? ((_, _) => { }));

    [Fact]
    public async Task WhenTheConfigurationChangesDuringATurnThatThenFailsWithAConfigurationError_ThenAutomaticRunsOnlyBackOff()
    {
        // Arrange
        var time = new ManualTimeProvider(new DateTimeOffset(2026, 10, 10, 12, 0, 0, TimeSpan.Zero));
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var test = await AgentTestContext.StartAsync(
            (agent, provider) =>
            {
                agent.WatchPaths = ["/Temperature"];
                provider.Handler = async (_, _, _) =>
                {
                    if (provider.Requests.Count == 1)
                    {
                        // The request of the old configuration fails after the new one was saved.
                        await release.Task;
                        throw new AgentTurnException(AgentFailureKind.Configuration, "Invalid API key");
                    }

                    return new AgentTurnResult("[quiet] ok", null, null);
                };
            },
            timeProvider: time);
        test.ReleaseOnDispose(release);
        test.Agent.RunNow();
        await AsyncTestHelpers.WaitUntilAsync(() => test.Provider.Requests.Count == 1);

        // Act
        await test.Agent.ApplyConfigurationAsync(CancellationToken.None);
        release.SetResult();
        await AsyncTestHelpers.WaitUntilAsync(() => test.Agent.Timeline.Entries.Count == 1 && !test.Agent.IsBusy);
        var statusAfterTheFailure = test.Agent.Status;
        time.Advance(TimeSpan.FromMinutes(1));
        test.Root.Temperature = 30;

        // Assert
        Assert.Equal(ServiceStatus.Error, statusAfterTheFailure);
        await AsyncTestHelpers.WaitUntilAsync(() => test.Provider.Requests.Count == 2, message: "The watched change should start a run after the backoff.");
    }

    [Fact]
    public async Task WhenTheConfigurationChangesWhileAConfigurationFailureIsRecorded_ThenTheAgentEndsIdle()
    {
        // Arrange
        var isReconfigured = 0;
        await using var test = await StartAsync((agent, provider) => provider.Handler = (_, _, _) =>
            throw new AgentTurnException(AgentFailureKind.Configuration, "Invalid API key"));
        test.Agent.StateChanged += () =>
        {
            // Raised once the error entry is recorded, after the failure paused the agent and before its status is
            // written; a change saved there lifts the pause again.
            if (test.Agent.Timeline.Entries.Count == 1 && Interlocked.Exchange(ref isReconfigured, 1) == 0)
            {
                _ = test.Agent.ApplyConfigurationAsync(CancellationToken.None);
            }
        };

        // Act
        test.Agent.RunNow();
        await AsyncTestHelpers.WaitUntilAsync(() =>
            test.Agent is { IsBusy: false, StatusMessage: not LlmAgent.BackgroundRunStatusMessage } && test.Agent.Timeline.Entries.Count == 1);

        // Assert
        Assert.Equal(1, isReconfigured);
        Assert.Equal(ServiceStatus.Running, test.Agent.Status);
        Assert.Equal("Idle", test.Agent.StatusMessage);
    }

    [Fact]
    public async Task WhenAnUnrelatedChangeIsSavedWhileTheFailureOfATurnThatSawTheIntervalsFixedIsRecorded_ThenTheStatusShowsTheFailure()
    {
        // Arrange
        var isReconfigured = 0;
        await using var test = await StartAsync();
        test.Agent.PollInterval = TimeSpan.FromDays(400);
        await test.Agent.ApplyConfigurationAsync(CancellationToken.None);
        test.Provider.Handler = async (_, _, _) =>
        {
            // The fix is saved while the turn runs, so the turn is left to report it.
            test.Agent.PollInterval = null;
            await test.Agent.ApplyConfigurationAsync(CancellationToken.None);
            throw new AgentTurnException(AgentFailureKind.Transient, "backend broke");
        };
        test.Agent.StateChanged += () =>
        {
            // Raised once the error entry is recorded, after the failure was reported and before its status is
            // written; this change neither breaks nor fixes anything.
            if (test.Agent.Timeline.Entries.Count == 2 && Interlocked.Exchange(ref isReconfigured, 1) == 0)
            {
                _ = test.Agent.ApplyConfigurationAsync(CancellationToken.None);
            }
        };

        // Act
        await test.Agent.SendMessageAsync("Hello", CancellationToken.None);

        // Assert
        Assert.Equal(1, isReconfigured);
        Assert.Equal(ServiceStatus.Error, test.Agent.Status);
        Assert.Equal("backend broke", test.Agent.StatusMessage);
    }

    [Fact]
    public async Task WhenTheAgentStopsDuringAChat_ThenItReportsNoIdleStatusBeforeItIsStopped()
    {
        // Arrange
        await using var test = await StartAsync((agent, provider) => provider.Handler = WaitForCancellationAsync);
        var chat = test.Agent.SendMessageAsync("Hello", CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => test.Agent.IsBusy);
        var statusMessages = new ConcurrentQueue<string?>();
        using var subscription = ((IInterceptorSubject)test.Agent).Context.GetPropertyChangeObservable(ImmediateScheduler.Instance)
            .Where(change => ReferenceEquals(change.Property.Subject, test.Agent) &&
                             change.Property.Name == nameof(LlmAgent.StatusMessage))
            .Subscribe(change => statusMessages.Enqueue(change.GetNewValue<string?>()));

        // Act
        await test.StopAgentAsync();
        await chat;

        // Assert
        Assert.DoesNotContain("Idle", statusMessages);
        Assert.Equal(ServiceStatus.Stopped, test.Agent.Status);
    }

    [Fact]
    public async Task WhenAChatFailsWhileTheIntervalsAreInvalid_ThenTheStatusStillShowsTheConfigurationError()
    {
        // Arrange
        await using var test = await StartAsync((agent, provider) => provider.Handler = (_, _, _) =>
            throw new AgentTurnException(AgentFailureKind.Transient, "backend broke"));
        test.Agent.PollInterval = TimeSpan.FromDays(400);
        await test.Agent.ApplyConfigurationAsync(CancellationToken.None);

        // Act
        await test.Agent.SendMessageAsync("Hello", CancellationToken.None);

        // Assert
        Assert.Equal(ServiceStatus.Error, test.Agent.Status);
        Assert.Contains("Poll interval must not exceed", test.Agent.StatusMessage);
        Assert.Equal("backend broke", test.Agent.Timeline.Entries[^1].Text);
    }

    [Fact]
    public async Task WhenAUsageLimitPauseEndsAfterALaterRunFailed_ThenTheStatusKeepsTheFailure()
    {
        // Arrange
        var time = new ManualTimeProvider(new DateTimeOffset(2026, 10, 10, 12, 0, 0, TimeSpan.Zero));
        await using var test = await AgentTestContext.StartAsync(
            (agent, provider) =>
            {
                agent.WatchPaths = ["/Temperature"];
                provider.Handler = (_, _, _) => provider.Requests.Count == 1
                    ? throw new AgentTurnException(AgentFailureKind.UsageLimit, "Usage limit reached", retryAfter: time.GetUtcNow().AddMinutes(1))
                    : throw new AgentTurnException(AgentFailureKind.Transient, "backend broke");
            },
            timeProvider: time);
        await test.RunNowAndWaitAsync();
        await test.RunNowAndWaitAsync();
        await AsyncTestHelpers.WaitUntilAsync(() => time.PendingTimerCount == 1);

        // Act
        time.Advance(TimeSpan.FromMinutes(1));

        // Assert - the change waits for the backoff of two minutes on a timer that the scheduler creates only after it
        // handled the end of the pause.
        await AsyncTestHelpers.WaitUntilAsync(() => time.PendingTimerCount == 0);
        test.Root.Temperature = 30;
        await AsyncTestHelpers.WaitUntilAsync(() => time.PendingTimerCount == 1);
        Assert.Equal(ServiceStatus.Error, test.Agent.Status);
        Assert.Equal("backend broke", test.Agent.StatusMessage);
    }

    [Fact]
    public async Task WhenAUsageLimitOfAChatEndsBeforeItsFailureIsRecorded_ThenTheAgentEndsIdle()
    {
        // Arrange
        var time = new ManualTimeProvider(new DateTimeOffset(2026, 10, 10, 12, 0, 0, TimeSpan.Zero));
        await using var test = await AgentTestContext.StartAsync(
            (agent, provider) =>
            {
                // The loop then waits on a poll timer, and creates a new one once it handled the end of the pause.
                agent.PollInterval = TimeSpan.FromHours(1);
                agent.TurnTimeout = TimeSpan.Zero;
                provider.Handler = (_, _, _) => throw new AgentTurnException(
                    AgentFailureKind.UsageLimit, "Usage limit reached", retryAfter: time.GetUtcNow());
            },
            timeProvider: time);
        await AsyncTestHelpers.WaitUntilAsync(() => time.PendingTimerCount == 1);
        var createdTimerCount = time.CreatedTimerCount;
        var hasLoopHandledThePause = false;
        test.Agent.StateChanged += () =>
        {
            // Raised once the error entry is recorded, after the failure was reported and before its status is
            // written; the loop ends the pause meanwhile and finds the agent busy.
            if (test.Agent.Timeline.Entries.Count == 2 && !hasLoopHandledThePause)
            {
                hasLoopHandledThePause = SpinWait.SpinUntil(() => time.CreatedTimerCount > createdTimerCount, TimeSpan.FromSeconds(30));
            }
        };

        // Act
        await test.Agent.SendMessageAsync("Hello", CancellationToken.None);

        // Assert
        Assert.True(hasLoopHandledThePause);
        Assert.Equal(ServiceStatus.Running, test.Agent.Status);
        Assert.Equal("Idle", test.Agent.StatusMessage);
    }

    [Fact]
    public async Task WhenAUsageLimitOfAChatEndsAfterItsFailureIsRecordedButBeforeTheTurnEnds_ThenTheAgentEndsIdle()
    {
        // Arrange
        var time = new ManualTimeProvider(new DateTimeOffset(2026, 10, 10, 12, 0, 0, TimeSpan.Zero));
        await using var test = await AgentTestContext.StartAsync(
            (agent, provider) =>
            {
                // The loop then waits on a timer, and creates a new one once it handled the failure or the end of the pause.
                agent.PollInterval = TimeSpan.FromHours(1);
                agent.TurnTimeout = TimeSpan.Zero;
                provider.Handler = (_, _, _) => throw new AgentTurnException(
                    AgentFailureKind.UsageLimit, "Usage limit reached", retryAfter: time.GetUtcNow().AddMinutes(1));
            },
            timeProvider: time);
        await AsyncTestHelpers.WaitUntilAsync(() => time.PendingTimerCount == 1);
        var createdTimerCount = time.CreatedTimerCount;
        var hasLoopHandledThePause = false;
        ServiceStatus? statusBeforeTheTurnEnded = null;
        var interceptor = new BeforeTurnEndInterceptor(test.Agent, () =>
        {
            // The failure status is written; the loop waits for the end of the pause, which comes before the agent is
            // no longer busy.
            var hasLoopHandledTheFailure = SpinWait.SpinUntil(() => time.CreatedTimerCount > createdTimerCount, TimeSpan.FromSeconds(30));
            statusBeforeTheTurnEnded = test.Agent.Status;
            var pauseTimerCount = time.CreatedTimerCount;
            time.Advance(TimeSpan.FromMinutes(1));
            hasLoopHandledThePause = hasLoopHandledTheFailure &&
                SpinWait.SpinUntil(() => time.CreatedTimerCount > pauseTimerCount, TimeSpan.FromSeconds(30));
        });
        ((IInterceptorSubject)test.Agent).Context.AddService(interceptor);

        // Act
        await test.Agent.SendMessageAsync("Hello", CancellationToken.None);

        // Assert
        Assert.True(hasLoopHandledThePause);
        Assert.Equal(ServiceStatus.Unavailable, statusBeforeTheTurnEnded);
        Assert.Equal(ServiceStatus.Running, test.Agent.Status);
        Assert.Equal("Idle", test.Agent.StatusMessage);
    }

    [Fact]
    public async Task WhenATurnEndsWhileAChatWaits_ThenTheWaitingMessageStaysUntilTheChatLeaves()
    {
        // Arrange
        var releaseTurn = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseUpkeep = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var test = await StartAsync((agent, provider) =>
        {
            provider.Handler = async (_, _, cancellationToken) =>
            {
                await releaseTurn.Task.WaitAsync(cancellationToken);
                return new AgentTurnResult("Answer", null, null);
            };
            provider.ChatTurnCompletedHandler = _ => releaseUpkeep.Task;
        });
        test.ReleaseOnDispose(releaseTurn, releaseUpkeep);
        var first = test.Agent.SendMessageAsync("First", CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => test.Provider.Requests.Count == 1);
        using var cancellation = new CancellationTokenSource();
        var second = test.Agent.SendMessageAsync("Second", cancellation.Token);

        // Act: the first turn ends and its upkeep keeps holding the gate, so the second message still waits.
        releaseTurn.SetResult();
        await first;
        await AsyncTestHelpers.WaitUntilAsync(() => test.Agent.StatusMessage == LlmAgent.WaitingStatusMessage);

        // Assert
        Assert.False(test.Agent.IsBusy);
        Assert.Equal(ServiceStatus.Running, test.Agent.Status);
        Assert.Equal(LlmAgent.WaitingStatusMessage, test.Agent.StatusMessage);

        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second);
        Assert.Equal(ServiceStatus.Running, test.Agent.Status);
        Assert.Equal("Idle", test.Agent.StatusMessage);
        Assert.Single(test.Provider.Requests);
    }

    [Fact]
    public async Task WhenAChatIsAnsweredWhileAnotherChatWaits_ThenTheStatusShowsAnswering()
    {
        // Arrange
        var releaseBackground = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseChat = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var test = await AgentTestContext.StartAsync(
            (agent, provider) => provider.Handler = async (request, _, cancellationToken) =>
            {
                await (request.Kind == AgentTurnKind.Background ? releaseBackground.Task : releaseChat.Task).WaitAsync(cancellationToken);
                return new AgentTurnResult("[quiet] ok", null, null);
            },
            // Without storage, appending the user entry completes synchronously, so a send returns only once the chat
            // waits for the gate.
            options: new() { HasDataDirectory = false });
        test.ReleaseOnDispose(releaseBackground, releaseChat);
        test.Agent.RunNow();
        await AsyncTestHelpers.WaitUntilAsync(() => test.Provider.Requests.Count == 1);
        var first = test.Agent.SendMessageAsync("First", CancellationToken.None);
        using var cancellation = new CancellationTokenSource();
        var second = test.Agent.SendMessageAsync("Second", cancellation.Token);
        Assert.Equal(LlmAgent.WaitingStatusMessage, test.Agent.StatusMessage);

        // Act: the first message enters the gate after the background run while the second one still waits.
        releaseBackground.SetResult();
        await AsyncTestHelpers.WaitUntilAsync(() => test.Provider.Requests.Count == 2);

        // Assert
        Assert.Equal(AgentTurnKind.Chat, test.Provider.GetRequests()[1].Kind);
        Assert.Equal(ServiceStatus.Running, test.Agent.Status);
        Assert.Equal(LlmAgent.AnsweringStatusMessage, test.Agent.StatusMessage);

        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second);
        releaseChat.SetResult();
        await first;
        Assert.Equal(2, test.Provider.Requests.Count);
    }

    [Fact]
    public async Task WhenAnAgentWithoutStorageRestarts_ThenItKeepsItsTimelineAndMemoryInstances()
    {
        // Arrange
        await using var test = await AgentTestContext.StartAsync(options: new() { HasDataDirectory = false });
        await test.Agent.SendMessageAsync("Hello", CancellationToken.None);
        var timeline = test.Agent.Timeline;
        var memory = test.Agent.Memory;

        // Act
        await test.RestartAgentAsync();

        // Assert - an append of a run that outlives its stop lands in the instance that the restarted agent shows.
        Assert.Same(timeline, test.Agent.Timeline);
        Assert.Same(memory, test.Agent.Memory);
        Assert.Equal(
            [AgentTimelineEntryKind.User, AgentTimelineEntryKind.Assistant],
            test.Agent.Timeline.Entries.Select(entry => entry.Kind));
    }

    [Fact]
    public async Task WhenTheAgentRestarts_ThenItKeepsItsTimelineInstanceWithItsEntries()
    {
        // Arrange
        await using var test = await StartAsync();
        await test.Agent.SendMessageAsync("Hello", CancellationToken.None);
        var timeline = test.Agent.Timeline;

        // Act
        await test.RestartAgentAsync();

        // Assert - an append of the stopped run and the load of the restart share the instance and its file lock.
        Assert.Same(timeline, test.Agent.Timeline);
        Assert.Equal(
            [AgentTimelineEntryKind.User, AgentTimelineEntryKind.Assistant],
            test.Agent.Timeline.Entries.Select(entry => entry.Kind));
    }

    [Fact]
    public async Task WhenAToolCallEndsAfterItsTurnReturned_ThenTheEntryOfTheTurnRecordsIt()
    {
        // Arrange
        var time = new ManualTimeProvider(new DateTimeOffset(2026, 10, 10, 12, 0, 0, TimeSpan.Zero));
        var toolSource = new BlockingToolSource();
        await using var test = await StartWithRunningToolCallAsync(toolSource, time, logger: null);
        var chat = test.Agent.SendMessageAsync("Hello", CancellationToken.None);

        // The turn waits for the running call on the timer of its bounded wait.
        await AsyncTestHelpers.WaitUntilAsync(() => time.PendingTimerCount == 1);

        // Act
        toolSource.Release.SetResult();
        await chat;

        // Assert
        Assert.Equal("browse", Assert.Single(test.Agent.Timeline.Entries[^1].ToolCalls).Name);
    }

    [Fact]
    public async Task WhenAToolCallOutlastsTheWaitAfterItsTurn_ThenItIsLoggedAsMissingFromTheTimeline()
    {
        // Arrange
        var time = new ManualTimeProvider(new DateTimeOffset(2026, 10, 10, 12, 0, 0, TimeSpan.Zero));
        var toolSource = new BlockingToolSource();
        var logger = new RecordingLogger<LlmAgent>();
        await using var test = await StartWithRunningToolCallAsync(toolSource, time, logger);
        var chat = test.Agent.SendMessageAsync("Hello", CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => time.PendingTimerCount == 1);

        // Act
        time.Advance(TimeSpan.FromSeconds(5));
        await chat;
        toolSource.Release.SetResult();

        // Assert
        Assert.Empty(test.Agent.Timeline.Entries[^1].ToolCalls);
        await AsyncTestHelpers.WaitUntilAsync(
            () => logger.Warnings.Any(warning => warning.Contains("browse", StringComparison.Ordinal)),
            message: "The late call should be logged with its tool name.");
    }

    /// <summary>Starts an agent whose turn leaves a call of <paramref name="toolSource"/> running when it returns.</summary>
    private static async Task<AgentTestContext<FakeProvider>> StartWithRunningToolCallAsync(
        BlockingToolSource toolSource, TimeProvider time, RecordingLogger<LlmAgent>? logger)
    {
        var test = await AgentTestContext.StartAsync(
            (agent, provider) =>
            {
                agent.AllowedTools = ["browse"];
                agent.TurnTimeout = TimeSpan.Zero;
                provider.Handler = async (request, _, _) =>
                {
                    // The backend no longer waits for the call, as a timed out CLI turn does for a call over the MCP route.
                    _ = request.Tools.Tools.First(tool => tool.Name == "browse")
                        .Handler(JsonSerializer.SerializeToElement(new { }), CancellationToken.None);
                    await toolSource.Started.Task;
                    return new AgentTurnResult("Done.", null, null);
                };
            },
            time,
            new AgentTestOptions { Logger = logger, ToolSource = toolSource });
        test.ReleaseOnDispose(toolSource.Release);
        return test;
    }

    private static async Task<AgentTurnResult> WaitForCancellationAsync(
        AgentTurnRequest request, IProgress<AgentTurnUpdate> progress, CancellationToken cancellationToken)
    {
        await Task.Delay(Timeout.Infinite, cancellationToken);
        return new AgentTurnResult(string.Empty, null, null);
    }
}

/// <summary>Runs a callback once, before the agent's <see cref="LlmAgent.IsBusy"/> is written false at the end of a turn.</summary>
internal sealed class BeforeTurnEndInterceptor : IWriteInterceptor
{
    private readonly LlmAgent _agent;
    private readonly Action _callback;
    private int _isCalled;

    public BeforeTurnEndInterceptor(LlmAgent agent, Action callback)
    {
        _agent = agent;
        _callback = callback;
    }

    public void WriteProperty<TProperty>(ref PropertyWriteContext<TProperty> context, WriteInterceptionDelegate<TProperty> next)
    {
        if (ReferenceEquals(context.Property.Subject, _agent) &&
            context.Property.Name == nameof(LlmAgent.IsBusy) &&
            context.NewValue is false &&
            Interlocked.Exchange(ref _isCalled, 1) == 0)
        {
            _callback();
        }

        next(ref context);
    }
}

/// <summary>Offers a browse tool whose calls run until the test releases them.</summary>
internal sealed class BlockingToolSource : IAgentToolSource
{
    public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public IReadOnlyList<McpToolInfo> CreateTools(bool isReadOnly, IMcpAccessPolicy accessPolicy) =>
    [
        new McpToolInfo
        {
            Name = "browse",
            Description = "browse",
            InputSchema = JsonSerializer.SerializeToElement(new { type = "object" }),
            Handler = async (_, _) =>
            {
                Started.TrySetResult();
                await Release.Task;
                return "done";
            }
        }
    ];

    public Func<RegisteredSubjectProperty, bool> CreateReadCheck(IMcpAccessPolicy accessPolicy) => _ => true;
}
