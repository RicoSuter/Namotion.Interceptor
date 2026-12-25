using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Namotion.Devices.Matter.ThreadNetwork;
using Namotion.Interceptor.Testing;
using Namotion.Matter.Testing;

namespace Namotion.Devices.Matter.Tests.ThreadNetwork;

/// <summary>A network HomeBlaze created is turned on by a later check when turning it on did not happen in the check that created it.</summary>
public class ThreadCreatedNetworkTests
{
    [Fact]
    public async Task WhenTheAnswerToTheCreationIsLost_ThenALaterCheckTurnsTheNetworkOn()
    {
        // Arrange: the border router creates the network, but its answer never arrives
        await using var router = await FakeThreadBorderRouter.StartAsync();
        var creation = LoseCreationAnswer(router, panId => FakeThreadBorderRouter.CreateDataset("Created", panId: panId));
        await using var session = await ThreadBorderRouterTestSession.StartAsync(router.Url);
        await creation.WaitAsync(TestTimeouts.Default);
        session.Time.Advance(ThreadBorderRouterConnection.RequestTimeout);
        await session.WaitForIdleChecksAsync();
        Assert.NotNull(session.Controller.ThreadProblem);

        // Act
        router.Override = null;
        await session.CheckOnceAsync();

        // Assert
        Assert.Equal("leader", router.State);
        Assert.Equal(ThreadBorderRouterState.Leader, session.Controller.ThreadState);
        Assert.Null(session.Controller.ThreadProblem);
    }

    [Fact]
    public async Task WhenReadingTheCreatedNetworkBackFails_ThenALaterCheckTurnsItOn()
    {
        // Arrange: the second read of the dataset, directly after the creation, fails
        await using var router = await FakeThreadBorderRouter.StartAsync();
        var reads = 0;
        router.Override = context => Task.FromResult(
            context.Request is { Method: "GET", Path.Value: "/node/dataset/active" } && Interlocked.Increment(ref reads) == 2 && Fail(context));
        await using var session = await ThreadBorderRouterTestSession.StartAsync(router.Url);
        await session.WaitForIdleChecksAsync();
        Assert.NotNull(session.Controller.ThreadProblem);
        Assert.NotNull(router.Dataset);
        Assert.Equal("disabled", router.State);

        // Act
        await session.CheckOnceAsync();

        // Assert
        Assert.Equal("leader", router.State);
        Assert.Null(session.Controller.ThreadProblem);
    }

    [Fact]
    public async Task WhenTheConnectionEndsDuringTheCreation_ThenACheckOfTheNextConnectionTurnsTheNetworkOn()
    {
        // Arrange
        await using var router = await FakeThreadBorderRouter.StartAsync();
        var creation = LoseCreationAnswer(router, panId => FakeThreadBorderRouter.CreateDataset("Created", panId: panId));
        await using var session = await ThreadBorderRouterTestSession.StartAsync(router.Url);
        await creation.WaitAsync(TestTimeouts.Default);

        // Act
        await session.Controller.StopAsync(CancellationToken.None);
        router.Override = null;
        await session.StartControllerAsync();
        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller.ThreadState == ThreadBorderRouterState.Leader, () => session.Controller.ThreadProblem);

        // Assert
        Assert.Equal("leader", router.State);
    }

    [Fact]
    public async Task WhenAnotherNetworkIsOnTheBorderRouterAfterACreationWithoutAnswer_ThenItStaysOff()
    {
        // Arrange: someone else's network, with another PAN ID, is on the border router when the answer is lost
        await using var router = await FakeThreadBorderRouter.StartAsync();
        var creation = LoseCreationAnswer(router, panId => FakeThreadBorderRouter.CreateDataset("Other", panId: (ushort)(panId ^ 1)));
        await using var session = await ThreadBorderRouterTestSession.StartAsync(router.Url);
        await creation.WaitAsync(TestTimeouts.Default);
        session.Time.Advance(ThreadBorderRouterConnection.RequestTimeout);
        await session.WaitForIdleChecksAsync();
        Assert.NotNull(session.Controller.ThreadProblem);

        // Act
        router.Override = null;
        await session.CheckOnceAsync();

        // Assert
        Assert.Equal("disabled", router.State);
        Assert.Contains("turned off", session.Controller.ThreadProblem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenTheBorderRouterUrlChangesWhileACreationIsPending_ThenTheNetworkOfTheOtherBorderRouterStaysOff()
    {
        // Arrange: the answer to the creation is lost, and the other border router has a network that is off and has
        // the requested PAN ID
        await using var router = await FakeThreadBorderRouter.StartAsync();
        var creation = LoseCreationAnswer(router, panId => FakeThreadBorderRouter.CreateDataset("Created", panId: panId));
        await using var other = await FakeThreadBorderRouter.StartAsync();
        await using var session = await ThreadBorderRouterTestSession.StartAsync(router.Url);
        var panId = await creation.WaitAsync(TestTimeouts.Default);
        other.Dataset = FakeThreadBorderRouter.CreateDataset("Other", panId: panId);

        // Act
        session.Controller.ThreadBorderRouterUrl = other.Url;
        await session.Controller.ApplyConfigurationAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller.ThreadProblem?.Contains("turned off", StringComparison.Ordinal) == true,
            () => session.Controller.ThreadProblem);

        // Assert
        Assert.Equal("disabled", other.State);
    }

    [Fact]
    public async Task WhenTheConnectionIsLostWhileTheCreatedNetworkIsTurnedOn_ThenTheNextConnectionTurnsItOn()
    {
        // Arrange: the first request to turn Thread on waits, and fails once the connection is lost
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
        await using var other = await ThreadBorderRouterTestSession.CreateAsync(null);
        await using var session = await ThreadBorderRouterTestSession.StartAsync(router.Url);
        session.Controller.RetryInterval = TimeSpan.FromHours(1);
        await isRequested.Task.WaitAsync(TestTimeouts.Default);

        // Act: the next connection is to another server, as the first one refuses new connections
        session.Server.CloseClient();
        await AsyncTestHelpers.WaitUntilAsync(() => !session.Controller.IsConnected);
        answer.SetResult();
        session.Controller.ServerUrl = other.Server.Url.ToString();
        await session.Controller.ApplyConfigurationAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller.ThreadState == ThreadBorderRouterState.Leader, () => session.Controller.ThreadProblem);

        // Assert
        Assert.Equal("leader", router.State);
    }

    /// <summary>
    /// Answers the request that creates a network by putting a dataset on the border router, without an answer until the
    /// request is aborted.
    /// </summary>
    /// <returns>A task with the requested PAN ID, which completes when the request arrived.</returns>
    private static Task<ushort> LoseCreationAnswer(FakeThreadBorderRouter router, Func<ushort, string> createDataset)
    {
        var requestedPanId = new TaskCompletionSource<ushort>(TaskCreationOptions.RunContinuationsAsynchronously);
        router.Override = async context =>
        {
            if (context.Request is not { Method: "PUT", Path.Value: "/node/dataset/active" })
            {
                return false;
            }

            using var reader = new StreamReader(context.Request.Body);
            var panId = JsonNode.Parse(await reader.ReadToEndAsync())!["panId"]!.GetValue<ushort>();
            router.Dataset = createDataset(panId);
            requestedPanId.TrySetResult(panId);
            try
            {
                await Task.Delay(Timeout.Infinite, context.RequestAborted);
            }
            catch (OperationCanceledException)
            {
                // The client gave up.
            }

            return true;
        };
        return requestedPanId.Task;
    }

    private static bool Fail(HttpContext context)
    {
        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        return true;
    }
}
