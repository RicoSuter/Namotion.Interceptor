using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Testing;

namespace Namotion.Devices.Matter.Tests;

/// <summary>
/// Configuration changes and lost connections during a check. Each test stops the code at the decisive point with a
/// gate, or lets the interval between two checks pass once while the checks are idle.
/// </summary>
public class ThreadBorderRouterRaceTests
{
    private const string ActiveDataset = "/node/dataset/active";

    [Fact]
    public async Task WhenBothUrlsAreApplied_ThenTheNewBorderRouterIsNotUsedWithThePreviousServer()
    {
        // Arrange: only the new server has a network. The events are stopped, so the previous connection cannot end.
        await using var router = await FakeThreadBorderRouter.StartAsync();
        await using var other = await ThreadBorderRouterTestSession.CreateAsync(null);
        other.Server.ServerInfo!["thread_credentials_set"] = true;
        await using var session = await ThreadBorderRouterTestSession.StartAsync(null);
        var resume = await session.StopEventsAsync();
        try
        {
            // Act
            session.Controller.ServerUrl = other.Server.Url.ToString();
            session.Controller.ThreadBorderRouterUrl = router.Url;
            await session.Controller.ApplyConfigurationAsync(CancellationToken.None);
            await AsyncTestHelpers.WaitUntilAsync(() => session.Controller.ThreadState is not null);
        }
        finally
        {
            resume.SetResult();
        }

        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller.ThreadProblem is not null || other.SentDatasets.Count > 0);

        // Assert
        Assert.True(router.Dataset is null, "A network was created.");
        Assert.Empty(other.SentDatasets);
        Assert.Contains("no new network was created", session.Controller.ThreadProblem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenTheIntervalPassesBeforeChangedUrlsAreApplied_ThenTheAppliedBorderRouterIsChecked()
    {
        // Arrange: the applied border router only answers with errors, so the server has no network
        await using var applied = await FakeThreadBorderRouter.StartAsync();
        applied.Override = RespondWithErrorAsync;
        await using var changed = await FakeThreadBorderRouter.StartAsync();
        await using var other = await ThreadBorderRouterTestSession.CreateAsync(null);
        await using var session = await ThreadBorderRouterTestSession.StartAsync(applied.Url);
        await session.WaitForIdleChecksAsync();

        // Act
        session.Controller.ServerUrl = other.Server.Url.ToString();
        session.Controller.ThreadBorderRouterUrl = changed.Url;
        await session.CheckOnceAsync();

        // Assert
        Assert.True(changed.Dataset is null, "A network was created on the border router that is not applied yet.");
        Assert.False(changed.Requests.Reader.TryRead(out _));
    }

    [Fact]
    public async Task WhenTheServerDisconnectsWhileTheBorderRouterAnswers_ThenNoNetworkIsCreated()
    {
        // Arrange
        await using var router = await FakeThreadBorderRouter.StartAsync();
        router.Override = RespondWithErrorAsync;
        await using var session = await ThreadBorderRouterTestSession.StartAsync(router.Url);
        session.Controller.RetryInterval = TimeSpan.FromHours(1);
        await session.WaitForIdleChecksAsync();
        var (isRequested, answer) = StopFirstRead(router);
        session.Time.Advance(ThreadBorderRouterMonitor.CheckInterval);
        await isRequested.WaitAsync(TestTimeouts.Default);

        // Act
        session.Server.CloseClient();
        await AsyncTestHelpers.WaitUntilAsync(() => !session.Controller.IsConnected);
        answer.SetResult();
        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller.ThreadState is not null);

        // Assert
        Assert.True(router.Dataset is null, "A network was created.");
        Assert.Null(session.Controller.ThreadProblem);
    }

    [Fact]
    public async Task WhenTheServerDisconnectsWhileItIsAskedForItsNetworks_ThenNoNetworkIsCreatedAndNoProblemIsShown()
    {
        // Arrange: the events are stopped, so the controller has not noticed the lost connection when the request fails
        await using var router = await FakeThreadBorderRouter.StartAsync();
        await using var session = await ThreadBorderRouterTestSession.CreateAsync(router.Url);
        session.UnansweredCommand = "get_all_credentials";
        await session.StartControllerAsync();
        var request = session.Server.ReadRequestAsync("get_all_credentials");
        await AsyncTestHelpers.WaitUntilAsync(() => request.IsCompleted || router.Dataset is not null);
        Assert.True(router.Dataset is null, "The network was created without asking the server.");
        var waitCount = session.Time.WaitCount;
        var resume = await session.StopEventsAsync();
        try
        {
            // Act
            session.Server.CloseClient();
            await AsyncTestHelpers.WaitUntilAsync(() => session.Time.WaitCount > waitCount);

            // Assert
            Assert.True(router.Dataset is null, "A network was created.");
            Assert.Null(session.Controller.ThreadProblem);
        }
        finally
        {
            resume.SetResult();
        }
    }

    [Fact]
    public async Task WhenTheServerDisconnectsWhileItGetsTheDataset_ThenNoProblemIsShown()
    {
        // Arrange: as above, with the request that passes the dataset on
        await using var router = await FakeThreadBorderRouter.StartAsync();
        router.Dataset = FakeThreadBorderRouter.CreateDataset("Existing");
        router.State = "leader";
        await using var session = await ThreadBorderRouterTestSession.CreateAsync(router.Url);
        session.UnansweredCommand = "set_thread_dataset";
        await session.StartControllerAsync();
        await session.Server.ReadRequestAsync("set_thread_dataset").WaitAsync(TestTimeouts.Default);
        var waitCount = session.Time.WaitCount;
        var resume = await session.StopEventsAsync();
        try
        {
            // Act
            session.Server.CloseClient();
            await AsyncTestHelpers.WaitUntilAsync(() => session.Time.WaitCount > waitCount);

            // Assert
            Assert.Null(session.Controller.ThreadProblem);
            Assert.DoesNotContain(session.Logger.Entries, entry => entry.Text.Contains("Thread dataset", StringComparison.Ordinal));
        }
        finally
        {
            resume.SetResult();
        }
    }

    [Fact]
    public async Task WhenTheServerReconnectsBeforeChangedUrlsAreApplied_ThenTheDatasetIsNotSentToTheNewServer()
    {
        // Arrange
        await using var router = await FakeThreadBorderRouter.StartAsync();
        router.Dataset = FakeThreadBorderRouter.CreateDataset("Existing");
        router.State = "leader";
        await using var other = await ThreadBorderRouterTestSession.CreateAsync(null);
        await using var session = await ThreadBorderRouterTestSession.StartAsync(router.Url);
        session.Controller.RetryInterval = TimeSpan.FromMilliseconds(1);
        await AsyncTestHelpers.WaitUntilAsync(() => session.SentDatasets.Count == 1);

        // Act: a save has set only the first URL when the connection is lost; the previous server then refuses it again
        session.Controller.ServerUrl = other.Server.Url.ToString();
        session.Server.CloseClient();
        await AsyncTestHelpers.WaitUntilAsync(() => other.SentDatasets.Count > 0 || session.Logger.Entries.Count(entry =>
            entry.Level == LogLevel.Warning && entry.Text.Contains("The connection to the Matter server", StringComparison.Ordinal)) > 1);

        // Assert
        Assert.Empty(other.SentDatasets);
        Assert.False(other.Server.Requests.Reader.TryRead(out _));

        // Act: the save goes on
        session.Controller.ThreadBorderRouterUrl = null;
        await session.Controller.ApplyConfigurationAsync(CancellationToken.None);
        await other.Server.ReadRequestAsync("start_listening").WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller is { IsConnected: true, ThreadState: null, ThreadNetworkName: null });

        // Assert
        Assert.Empty(other.SentDatasets);
    }

    [Fact]
    public async Task WhenTheBorderRouterUrlIsApplied_ThenThePreviousBorderRouterIsNotShown()
    {
        // Arrange
        await using var router = await FakeThreadBorderRouter.StartAsync();
        router.Dataset = FakeThreadBorderRouter.CreateDataset("First");
        router.State = "leader";
        await using var second = await FakeThreadBorderRouter.StartAsync();
        var (isRequested, answer) = StopFirstRead(second);
        await using var session = await ThreadBorderRouterTestSession.StartAsync(router.Url);
        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller.ThreadState == ThreadBorderRouterState.Leader);
        try
        {
            // Act
            session.Controller.ThreadBorderRouterUrl = second.Url;
            await session.Controller.ApplyConfigurationAsync(CancellationToken.None);
            await isRequested.WaitAsync(TestTimeouts.Default);

            // Assert
            Assert.Null(session.Controller.ThreadState);
            Assert.Null(session.Controller.ThreadNetworkName);
            Assert.Null(session.Controller.ThreadFirmware);
        }
        finally
        {
            answer.SetResult();
        }
    }

    [Fact]
    public async Task WhenTheConfigurationIsAppliedDuringAFailingCheck_ThenItsProblemIsNeitherShownNorLogged()
    {
        // Arrange
        await using var router = await FakeThreadBorderRouter.StartAsync();
        router.Dataset = FakeThreadBorderRouter.CreateDataset("First");
        router.State = "leader";
        await using var second = await FakeThreadBorderRouter.StartAsync();
        second.Dataset = FakeThreadBorderRouter.CreateDataset("Second");
        second.State = "leader";
        await using var session = await ThreadBorderRouterTestSession.StartAsync(router.Url);
        await session.WaitForIdleChecksAsync();
        var hasShownProblem = false;
        session.Controller.PropertyChanged += (_, change) =>
            hasShownProblem |= change.PropertyName == nameof(MatterController.ThreadProblem) && session.Controller.ThreadProblem is not null;

        // Act: the error is there, but the check has not looked at it yet
        router.Override = RespondWithErrorAsync;
        session.Time.RequestAnswered = () =>
        {
            session.Time.RequestAnswered = null;
            session.Controller.ThreadBorderRouterUrl = second.Url;
            _ = session.Controller.ApplyConfigurationAsync(CancellationToken.None);
        };
        session.Time.Advance(ThreadBorderRouterMonitor.CheckInterval);
        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller.ThreadNetworkName == "Second");

        // Assert
        Assert.False(hasShownProblem);
        Assert.DoesNotContain(session.Logger.Entries, entry => entry.Text.Contains("status 500", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenTheServerDisconnects_ThenAnUnsolvedProblemIsNotLoggedAsSolved()
    {
        // Arrange: without the server, the next check cannot tell whether the server still has a network
        await using var router = await FakeThreadBorderRouter.StartAsync();
        await using var session = await ThreadBorderRouterTestSession.CreateAsync(router.Url);
        session.Server.ServerInfo!["thread_credentials_set"] = true;
        session.Controller.RetryInterval = TimeSpan.FromHours(1);
        await session.StartControllerAsync();
        await session.WaitForIdleChecksAsync();
        session.Server.CloseClient();
        await AsyncTestHelpers.WaitUntilAsync(() => !session.Controller.IsConnected);

        // Act
        await session.CheckOnceAsync();

        // Assert
        Assert.Contains(session.Logger.Entries, entry => entry.Text.Contains("no new network was created", StringComparison.Ordinal));
        Assert.DoesNotContain(session.Logger.Entries, entry => entry.Text.Contains("works again", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenAChangedServerUrlIsApplied_ThenTheControllerConnectsToTheNewServer()
    {
        // Arrange
        await using var other = await ThreadBorderRouterTestSession.CreateAsync(null);
        await using var session = await ThreadBorderRouterTestSession.StartAsync(null);

        // Act
        session.Controller.ServerUrl = other.Server.Url.ToString();
        await session.Controller.ApplyConfigurationAsync(CancellationToken.None);

        // Assert
        await other.Server.ReadRequestAsync("start_listening").WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller.Status == HomeBlaze.Abstractions.ServiceStatus.Running);
    }

    [Fact]
    public async Task WhenTheConnectionChangesWhileTheServerAnswersTheQuestionForItsNetworks_ThenNoNetworkIsCreated()
    {
        // Arrange: directly before the server answers, the connection loop has given up the connection
        await using var router = await FakeThreadBorderRouter.StartAsync();
        await using var session = await ThreadBorderRouterTestSession.CreateAsync(router.Url);
        session.BeforeCredentialsAnswer = () => session.Controller.Session.Connection = null;

        // Act
        await session.StartControllerAsync();
        await session.WaitForIdleChecksAsync();

        // Assert
        Assert.Contains("get_all_credentials", session.CredentialCommands);
        Assert.True(router.Dataset is null, "A network was created after the connection changed.");
        Assert.Null(session.Controller.ThreadProblem);
    }

    [Fact]
    public async Task WhenTheConfigurationIsAppliedAfterTheLastAnswerOfACheck_ThenItsResultIsNeverShown()
    {
        // Arrange: of a check of an existing network, the third request is the last one, for the firmware
        await using var router = await FakeThreadBorderRouter.StartAsync();
        router.Dataset = FakeThreadBorderRouter.CreateDataset("First");
        router.State = "leader";
        await using var second = await FakeThreadBorderRouter.StartAsync();
        var (isRequested, answer) = StopFirstRead(second);
        await using var session = await ThreadBorderRouterTestSession.StartAsync(null);
        var shownNames = new List<string?>();
        session.Controller.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(MatterController.ThreadNetworkName))
            {
                lock (shownNames)
                {
                    shownNames.Add(session.Controller.ThreadNetworkName);
                }
            }
        };
        var answers = 0;
        session.Time.RequestAnswered = () =>
        {
            if (Interlocked.Increment(ref answers) == 3)
            {
                session.Controller.ThreadBorderRouterUrl = second.Url;
                _ = session.Controller.ApplyConfigurationAsync(CancellationToken.None);
            }
        };

        try
        {
            // Act
            session.Controller.ThreadBorderRouterUrl = router.Url;
            await session.Controller.ApplyConfigurationAsync(CancellationToken.None);
            await isRequested.WaitAsync(TestTimeouts.Default);

            // Assert
            lock (shownNames)
            {
                Assert.DoesNotContain("First", shownNames);
            }

            Assert.Null(session.Controller.ThreadState);
        }
        finally
        {
            answer.SetResult();
        }
    }

    [Fact]
    public async Task WhenClearingTheStatusMakesASubscriberThrow_ThenTheControllerStaysConnectedAndALaterCheckShowsTheNewBorderRouter()
    {
        // Arrange: a subscriber throws once when the state of the first border router is cleared for the second one
        await using var router = await FakeThreadBorderRouter.StartAsync();
        router.Dataset = FakeThreadBorderRouter.CreateDataset("First");
        router.State = "leader";
        await using var second = await FakeThreadBorderRouter.StartAsync();
        second.Dataset = FakeThreadBorderRouter.CreateDataset("Second");
        second.State = "leader";
        await using var session = await ThreadBorderRouterTestSession.StartAsync(router.Url);
        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller.ThreadNetworkName == "First");
        var throws = 1;
        session.Controller.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(MatterController.ThreadState) && session.Controller.ThreadState is null &&
                Interlocked.Decrement(ref throws) >= 0)
            {
                throw new NotSupportedException("subscriber");
            }
        };

        // Act
        session.Controller.ThreadBorderRouterUrl = second.Url;
        await session.Controller.ApplyConfigurationAsync(CancellationToken.None);
        await session.CheckUntilAsync(() => session.Controller.ThreadNetworkName == "Second");

        // Assert
        Assert.True(session.Controller.IsConnected);
        Assert.Single(session.Logger.Entries, entry => entry.Text.Contains("could not be checked (NotSupportedException)", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenShowingAResultAndItsProblemMakesASubscriberThrow_ThenTheChecksGoOnAndReportItOnce()
    {
        // Arrange: the firmware request fails, and a subscriber throws for the first two problems, the one of the result and
        // the one that reports the error
        await using var router = await FakeThreadBorderRouter.StartAsync();
        router.Dataset = FakeThreadBorderRouter.CreateDataset("Existing");
        router.State = "leader";
        router.Override = context =>
        {
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            return Task.FromResult(context.Request.Path == "/node/coprocessor/version");
        };
        await using var session = await ThreadBorderRouterTestSession.StartAsync(null);
        var throws = 2;
        session.Controller.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(MatterController.ThreadProblem) && session.Controller.ThreadProblem is not null &&
                Interlocked.Decrement(ref throws) >= 0)
            {
                throw new NotSupportedException("subscriber");
            }
        };

        // Act
        session.Controller.ThreadBorderRouterUrl = router.Url;
        await session.Controller.ApplyConfigurationAsync(CancellationToken.None);
        await session.CheckUntilAsync(() => session.Controller.ThreadProblem?.Contains("status 500", StringComparison.Ordinal) == true);

        // Assert
        Assert.True(session.Controller.IsConnected);
        Assert.Equal(ThreadBorderRouterState.Leader, session.Controller.ThreadState);
        Assert.Single(session.Logger.Entries, entry => entry.Text.Contains("could not be checked (NotSupportedException)", StringComparison.Ordinal));
    }

    private static Task<bool> RespondWithErrorAsync(HttpContext context)
    {
        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        return Task.FromResult(true);
    }

    /// <summary>Stops the answer to the next read of the dataset; every request is answered as usual then.</summary>
    /// <returns>A task that completes when the read arrived, and the gate that lets its answer go.</returns>
    private static (Task IsRequested, TaskCompletionSource Answer) StopFirstRead(FakeThreadBorderRouter router)
    {
        var isRequested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var answer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        router.Override = async context =>
        {
            if (context.Request.Path == ActiveDataset && isRequested.TrySetResult())
            {
                await answer.Task;
            }

            return false;
        };
        return (isRequested.Task, answer);
    }
}
