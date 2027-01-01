using System.Text;
using Namotion.Devices.RtspCameras.Tests.Testing;
using Namotion.Interceptor.Testing;

namespace Namotion.Devices.RtspCameras.Tests.Rtsp;

public class RtspConnectionTeardownTests
{
    // Part of each login, and too much for the buffers of a connection when the camera does not read.
    private static readonly string LargeUsername = new('u', 16 * 1024 * 1024);

    [Fact]
    public async Task WhenConnectionIsDisposed_ThenSessionEnds()
    {
        // Arrange
        await using var server = new TestRtspServer();
        var connection = await server.OpenAsync();
        await connection.ReadFramesAsync(1);
        Assert.Equal(1, server.SessionCount);

        // Act
        await connection.DisposeAsync();

        // Assert
        Assert.Equal(0, server.SessionCount);
    }

    [Fact]
    public async Task WhenOpeningFailsAfterSetup_ThenSessionEnds()
    {
        // Arrange
        await using var server = new TestRtspServer
        {
            AnswerInstead = method => method == "PLAY" ? ["RTSP/1.0 500 Internal Server Error\r\nCSeq: 3\r\n\r\n"u8.ToArray()] : null
        };

        // Act
        var failure = await server.GetFailureAsync();

        // Assert
        Assert.Equal(server.GetMessage("answered with error 500."), failure.Message);
        Assert.Contains(server.ReceivedRequests, request => request.StartsWith("SETUP "));
        Assert.Equal(0, server.SessionCount);
    }

    [Theory]
    [InlineData($"WWW-Authenticate: {TestRtspServer.DigestChallenge}\r\n")]
    [InlineData("")]
    public async Task WhenLoginIsRefusedAfterSetup_ThenItIsNotSentAgainToEndTheSession(string challenge)
    {
        // Arrange
        var sequenceNumber = 3; // After DESCRIBE without and with the login and SETUP
        await using var server = new TestRtspServer
        {
            Username = "admin",
            Password = "secret",
            AnswerInstead = method => method == "PLAY"
                ? [Encoding.ASCII.GetBytes($"RTSP/1.0 401 Unauthorized\r\nCSeq: {++sequenceNumber}\r\n{challenge}\r\n")]
                : null
        };

        // Act
        var failure = await server.GetFailureAsync();

        // Assert
        Assert.True(failure.IsLoginRefused);
        Assert.StartsWith("PLAY ", server.ReceivedRequests[^1]);
    }

    [Fact]
    public async Task WhenOpeningIsCanceledAfterSetup_ThenSessionEnds()
    {
        // Arrange
        await using var server = new TestRtspServer { AnswerInstead = method => method == "PLAY" ? [] : null };
        using var cancellation = new CancellationTokenSource();
        var opening = server.OpenAsync(cancellationToken: cancellation.Token);
        await AsyncTestHelpers.WaitUntilAsync(() => server.ReceivedRequests.Any(request => request.StartsWith("PLAY ")));

        // Act
        await cancellation.CancelAsync();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => opening);
        Assert.Equal(0, server.SessionCount);
    }

    [Fact]
    public async Task WhenKeepAliveIsAnsweredDuringTeardown_ThenClosingStillWaitsForItsOwnAnswer()
    {
        // Arrange
        var timeProvider = new TimerRecordingTimeProvider();
        await using var server = new TestRtspServer
        {
            SessionTimeoutSeconds = 5,
            AnswerInstead = method => method switch
            {
                "OPTIONS" => [],
                "TEARDOWN" => ["RTSP/1.0 200 OK\r\nCSeq: 4\r\n\r\n"u8.ToArray()], // After DESCRIBE, SETUP and PLAY
                _ => null
            }
        };
        var connection = await server.OpenAsync(timeProvider: timeProvider);
        timeProvider.Advance(TimeSpan.FromSeconds(2));
        await AsyncTestHelpers.WaitUntilAsync(() => server.ReceivedRequests.Any(request => request.StartsWith("OPTIONS ")));

        // Act
        var closing = connection.DisposeAsync().AsTask();

        // Assert
        await Assert.ThrowsAsync<TimeoutException>(() => closing.WaitAsync(TimeSpan.FromMilliseconds(500)));
        timeProvider.Advance(TimeSpan.FromSeconds(1));
        await closing.WaitAsync(TestTimeouts.Default);
    }

    [Fact]
    public async Task WhenCameraDoesNotAnswerKeepAlive_ThenSessionStillEndsAtOnce()
    {
        // Arrange
        var timeProvider = new TestClock();
        await using var server = new TestRtspServer
        {
            SessionTimeoutSeconds = 5,
            AnswerInstead = method => method == "OPTIONS" ? [] : null
        };
        var connection = await server.OpenAsync(timeProvider: timeProvider);
        timeProvider.Advance(TimeSpan.FromSeconds(2));
        await AsyncTestHelpers.WaitUntilAsync(() => server.ReceivedRequests.Any(request => request.StartsWith("OPTIONS ")));

        // Act
        await connection.DisposeAsync().AsTask().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(0, server.SessionCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenCameraDoesNotRead_ThenDisposalEndsAfterOneSecond(bool isKeepAliveBlocked)
    {
        // Arrange
        var timeProvider = new TimerRecordingTimeProvider();
        await using var server = CreateServer(stopsReadingAfter: "PLAY");
        var connection = await server.OpenAsync(timeProvider: timeProvider);
        if (isKeepAliveBlocked)
        {
            timeProvider.Advance(TimeSpan.FromSeconds(2));
        }

        // Act
        var disposing = connection.DisposeAsync().AsTask();
        await timeProvider.WaitForTimerAsync(TimeSpan.FromSeconds(1));
        timeProvider.Advance(TimeSpan.FromSeconds(1));

        // Assert
        await disposing.WaitAsync(TestTimeouts.Default);
        server.DiscardUnread();
        await AsyncTestHelpers.WaitUntilAsync(() => server.OpenConnectionCount == 0);
    }

    [Fact]
    public async Task WhenCameraDoesNotReadWhileOpening_ThenOpeningEndsAfterTenSeconds()
    {
        // Arrange
        var timeProvider = new TestClock();
        await using var server = CreateServer(stopsReadingAfter: "DESCRIBE");
        var opening = Assert.ThrowsAsync<CameraException>(() => server.OpenAsync(timeProvider: timeProvider));
        await AsyncTestHelpers.WaitUntilAsync(() => server.ReceivedRequests.Count == 1);

        // Act
        await timeProvider.AdvanceUntilCompletedAsync(opening);

        // Assert
        Assert.Equal(server.GetMessage("did not answer."), (await opening).Message);
        server.DiscardUnread();
        await AsyncTestHelpers.WaitUntilAsync(() => server.OpenConnectionCount == 0);
    }

    [Fact]
    public async Task WhenCameraSendsVideoButDoesNotRead_ThenConnectionEndsWhenTheKeepAliveCannotBeSent()
    {
        // Arrange
        var timeProvider = new TestClock();
        await using var server = CreateServer(stopsReadingAfter: "PLAY");
        await using var connection = await server.OpenAsync(timeProvider: timeProvider);

        // Act, for several keep-alives, because Windows takes the first one whole, however large it is, and only the next one
        // blocks. The limit for sending is one of the socket and passes in real time.
        for (var keepAlive = 0; keepAlive < 3; keepAlive++)
        {
            await connection.ReadFramesAsync(5);
            timeProvider.Advance(TimeSpan.FromSeconds(2));
        }

        // Assert
        var failure = await connection.ReadToFailureAsync();
        Assert.Equal(server.GetMessage("did not answer."), failure.Message);
        server.DiscardUnread();
        await AsyncTestHelpers.WaitUntilAsync(() => server.OpenConnectionCount == 0);
    }

    [Fact]
    public async Task WhenOpeningIsCanceledWhileCameraDoesNotRead_ThenItEndsAtOnce()
    {
        // Arrange
        await using var server = CreateServer(stopsReadingAfter: "DESCRIBE");
        using var cancellation = new CancellationTokenSource();
        var opening = server.OpenAsync(timeProvider: new TestClock(), cancellationToken: cancellation.Token);
        await AsyncTestHelpers.WaitUntilAsync(() => server.ReceivedRequests.Count == 1);

        // Act
        await cancellation.CancelAsync();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => opening);
        server.DiscardUnread();
        await AsyncTestHelpers.WaitUntilAsync(() => server.OpenConnectionCount == 0);
    }

    private static TestRtspServer CreateServer(string stopsReadingAfter) =>
        new() { Username = LargeUsername, Password = "secret", StopsReadingAfter = stopsReadingAfter, SessionTimeoutSeconds = 5 };
}
