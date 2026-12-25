using Microsoft.AspNetCore.Http;
using Namotion.Devices.Matter.ThreadNetwork;
using Namotion.Interceptor.Testing;
using Namotion.Matter.Testing;

namespace Namotion.Devices.Matter.Tests.ThreadNetwork;

/// <summary>The checks of the border router run as long as the Matter connection, and use the configuration it was made with.</summary>
public class ThreadBorderRouterLifetimeTests
{
    [Fact]
    public async Task WhenTheConfigurationIsSavedWithTheSameUrls_ThenTheConnectionAndItsChecksStay()
    {
        // Arrange
        await using var router = await FakeThreadBorderRouter.StartAsync();
        router.Dataset = FakeThreadBorderRouter.CreateDataset("Existing");
        router.State = "leader";
        await using var session = await ThreadBorderRouterTestSession.StartAsync(router.Url);
        await session.WaitForIdleChecksAsync();
        var entryId = session.Controller.GetThreadEntryId();

        // Act: the save checks again at once
        session.Controller.RetryInterval = TimeSpan.FromMinutes(5);
        await session.Controller.ApplyConfigurationAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => session.Time.WaitCount == 2, () => $"Waits: {session.Time.WaitCount}");

        // Assert
        Assert.Equal(1, session.ConnectionCount);
        Assert.True(session.Controller.IsConnected);
        Assert.Equal(ThreadBorderRouterState.Leader, session.Controller.ThreadState);
        Assert.Equal(entryId, session.Controller.GetThreadEntryId());
        Assert.Single(session.SentDatasets);
    }

    [Fact]
    public async Task WhenTheBorderRouterUrlChanges_ThenTheControllerConnectsAgainAndChecksTheNewBorderRouter()
    {
        // Arrange
        await using var first = await FakeThreadBorderRouter.StartAsync();
        first.Dataset = FakeThreadBorderRouter.CreateDataset("First");
        first.State = "leader";
        await using var second = await FakeThreadBorderRouter.StartAsync();
        second.Dataset = FakeThreadBorderRouter.CreateDataset("Second");
        second.State = "leader";
        await using var session = await ThreadBorderRouterTestSession.StartAsync(first.Url);
        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller.ThreadNetworkName == "First");

        // Act
        session.Controller.ThreadBorderRouterUrl = second.Url;
        await session.Controller.ApplyConfigurationAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller.ThreadNetworkName == "Second");

        // Assert
        Assert.Equal(2, session.ConnectionCount);
        Assert.Equal(second.Dataset, session.SentDatasets[^1]);
        Assert.Equal(ThreadDataset.TryParse(second.Dataset)!.EntryId, session.Controller.GetThreadEntryId());
    }

    [Fact]
    public async Task WhenTheMatterConnectionEnds_ThenTheChecksStopAndTheirResultIsCleared()
    {
        // Arrange
        await using var router = await FakeThreadBorderRouter.StartAsync();
        router.Dataset = FakeThreadBorderRouter.CreateDataset("Existing");
        router.State = "leader";
        await using var session = await ThreadBorderRouterTestSession.StartAsync(router.Url);
        session.Controller.RetryInterval = TimeSpan.FromHours(1);
        await session.WaitForIdleChecksAsync();
        while (router.Requests.Reader.TryRead(out _))
        {
            // Only requests after the end count.
        }

        // Act
        session.Server.CloseClient();
        await AsyncTestHelpers.WaitUntilAsync(() => !session.Controller.IsConnected);
        session.Time.Advance(ThreadBorderRouterMonitor.CheckInterval);

        // Assert: the checks ended before the controller reported the connection lost, so no check runs afterwards
        Assert.False(router.Requests.Reader.TryRead(out var request), $"The border router got {request} after the connection ended.");
        Assert.Null(session.Controller.ThreadState);
        Assert.Null(session.Controller.ThreadNetworkName);
        Assert.Null(session.Controller.GetThreadEntryId());
    }

    [Theory]
    [InlineData(null, " ")]
    [InlineData(" ", null)]
    [InlineData("", " ")]
    public async Task WhenTheBorderRouterUrlIsEmptyOrWhiteSpace_ThenThereIsNoBorderRouterAndASaveKeepsTheConnection(string? url, string? savedUrl)
    {
        // Arrange
        await using var session = await ThreadBorderRouterTestSession.StartAsync(url);
        var dataset = FakeThreadBorderRouter.CreateDataset("Manual");

        // Act
        session.Controller.ThreadBorderRouterUrl = savedUrl;
        await session.Controller.ApplyConfigurationAsync(CancellationToken.None);
        await session.Controller.SetThreadDatasetAsync(dataset, CancellationToken.None);

        // Assert
        Assert.False(session.Controller.HasThreadBorderRouter);
        Assert.Equal(1, session.ConnectionCount);
        Assert.Equal(dataset, Assert.Single(session.SentDatasets));
    }

    [Fact]
    public async Task WhenOnlySpacesAroundTheBorderRouterUrlChange_ThenTheConnectionStays()
    {
        // Arrange
        await using var router = await FakeThreadBorderRouter.StartAsync();
        router.Dataset = FakeThreadBorderRouter.CreateDataset("Existing");
        router.State = "leader";
        await using var session = await ThreadBorderRouterTestSession.StartAsync(router.Url);
        await session.WaitForIdleChecksAsync();

        // Act
        session.Controller.ThreadBorderRouterUrl = $"  {router.Url} ";
        await session.Controller.ApplyConfigurationAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => session.Time.WaitCount == 2, () => $"Waits: {session.Time.WaitCount}");

        // Assert
        Assert.Equal(1, session.ConnectionCount);
        Assert.Equal(ThreadBorderRouterState.Leader, session.Controller.ThreadState);
    }

    [Fact]
    public async Task WhenTheBorderRouterUrlIsSetWithoutApplying_ThenTheConnectionKeepsItsConfiguration()
    {
        // Arrange
        await using var router = await FakeThreadBorderRouter.StartAsync();
        await using var session = await ThreadBorderRouterTestSession.StartAsync(null);
        var dataset = FakeThreadBorderRouter.CreateDataset("Manual");

        // Act: as an agent can write a configuration property without saving it
        session.Controller.ThreadBorderRouterUrl = router.Url;
        await session.Controller.SetThreadDatasetAsync(dataset, CancellationToken.None);

        // Assert
        Assert.False(session.Controller.HasThreadBorderRouter);
        Assert.Equal(dataset, Assert.Single(session.SentDatasets));
        Assert.False(router.Requests.Reader.TryRead(out _));
    }

    [Fact]
    public async Task WhenTheBorderRouterUrlIsRemovedWithoutApplying_ThenADatasetIsStillRefused()
    {
        // Arrange
        await using var router = await FakeThreadBorderRouter.StartAsync();
        router.Dataset = FakeThreadBorderRouter.CreateDataset("Existing");
        router.State = "leader";
        await using var session = await ThreadBorderRouterTestSession.StartAsync(router.Url);
        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller.ThreadState == ThreadBorderRouterState.Leader);

        // Act
        session.Controller.ThreadBorderRouterUrl = null;
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => session.Controller.SetThreadDatasetAsync(FakeThreadBorderRouter.CreateDataset("Manual"), CancellationToken.None));

        // Assert
        Assert.Contains("comes from the border router", exception.Message, StringComparison.Ordinal);
        Assert.True(session.Controller.HasThreadBorderRouter);
        Assert.Single(session.SentDatasets);
    }

    [Fact]
    public async Task WhenTurningOnTheCreatedNetworkFails_ThenALaterCheckTurnsItOn()
    {
        // Arrange: the first request to turn Thread on fails
        await using var router = await FakeThreadBorderRouter.StartAsync();
        var failures = 1;
        router.Override = context => Task.FromResult(
            context.Request is { Method: "PUT", Path.Value: "/node/state" } && Interlocked.Decrement(ref failures) >= 0 &&
            Fail(context));
        await using var session = await ThreadBorderRouterTestSession.StartAsync(router.Url);
        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller.ThreadProblem is not null);
        Assert.Contains("status 500", session.Controller.ThreadProblem, StringComparison.Ordinal);
        Assert.Equal("disabled", router.State);

        // Act
        await session.CheckOnceAsync();

        // Assert
        Assert.Equal("leader", router.State);
        Assert.Equal(ThreadBorderRouterState.Leader, session.Controller.ThreadState);
        Assert.Null(session.Controller.ThreadProblem);
    }

    [Fact]
    public async Task WhenTheConnectionEndsBeforeTheCreatedNetworkIsTurnedOn_ThenACheckOfTheNextConnectionTurnsItOn()
    {
        // Arrange: the connection ends while the border router is asked to turn Thread on, which it then does not
        await using var router = await FakeThreadBorderRouter.StartAsync();
        var isRequested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var answer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        router.Override = async context =>
        {
            if (context.Request is { Method: "PUT", Path.Value: "/node/state" } && isRequested.TrySetResult())
            {
                await answer.Task;
                return Fail(context);
            }

            return false;
        };
        await using var session = await ThreadBorderRouterTestSession.StartAsync(router.Url);
        await isRequested.Task.WaitAsync(TestTimeouts.Default);

        // Act
        await session.Controller.StopAsync(CancellationToken.None);
        answer.SetResult();
        Assert.Equal("disabled", router.State);
        await session.StartControllerAsync();
        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller.ThreadState == ThreadBorderRouterState.Leader,
            () => session.Controller.ThreadProblem);

        // Assert
        Assert.Equal("leader", router.State);
        var requests = new List<string>();
        while (router.Requests.Reader.TryRead(out var request))
        {
            requests.Add(request);
        }

        Assert.Single(requests, request => request == "PUT /node/dataset/active");
    }

    [Fact]
    public async Task WhenTheCreatedNetworkWasTurnedOnOnceAndThenOff_ThenItStaysOff()
    {
        // Arrange
        await using var router = await FakeThreadBorderRouter.StartAsync();
        await using var session = await ThreadBorderRouterTestSession.StartAsync(router.Url);
        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller.ThreadState == ThreadBorderRouterState.Leader);

        // Act: someone turns it off
        router.State = "disabled";
        await session.CheckOnceAsync();

        // Assert
        Assert.Equal("disabled", router.State);
        Assert.Contains("turned off", session.Controller.ThreadProblem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenTheBorderRouterNamesTheCreatedNetworkItself_ThenTheLogNamesItsName()
    {
        // Arrange
        await using var router = await FakeThreadBorderRouter.StartAsync();
        router.CreatedNetworkName = "OpenThread-1234";

        // Act
        await using var session = await ThreadBorderRouterTestSession.StartAsync(router.Url);
        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller.ThreadState == ThreadBorderRouterState.Leader);

        // Assert
        Assert.Contains(session.LogEntries, entry => entry.Text.StartsWith("Created the Thread network OpenThread-1234 on the border router.", StringComparison.Ordinal));
        Assert.Equal("OpenThread-1234", session.Controller.ThreadNetworkName);
    }

    private static bool Fail(HttpContext context)
    {
        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        return true;
    }
}
