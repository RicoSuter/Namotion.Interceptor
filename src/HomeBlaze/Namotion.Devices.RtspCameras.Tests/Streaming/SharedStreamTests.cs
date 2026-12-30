using HomeBlaze.Cameras.Abstractions.Video;
using Namotion.Devices.RtspCameras.Streaming;
using Namotion.Devices.RtspCameras.Tests.Testing;
using Namotion.Interceptor.Testing;

namespace Namotion.Devices.RtspCameras.Tests.Streaming;

public sealed class SharedStreamTests : IDisposable
{
    private const string PictureTimeoutMessage = "The camera at 192.168.1.123:554 sent no complete picture within 15 seconds.";

    private const string StoppedMessage = "The video has ended, because the camera was changed, stopped or removed.";

    private static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan Instant = TimeSpan.FromMilliseconds(1);

    private readonly TestVideoCamera _camera = new();

    public void Dispose() => _camera.Dispose();

    [Fact]
    public async Task WhenTenViewersWatch_ThenTheyShareOneConnectionAndItsFrames()
    {
        // Arrange
        var openings = Enumerable.Range(0, 10).Select(_ => _camera.OpenViewerAsync()).ToArray();
        var connection = await _camera.WaitForConnectionAsync();

        // Act
        connection.Send(0, isKeyFrame: true);
        connection.Send(1);
        var viewers = await Task.WhenAll(openings);
        var first = await ReadAllAsync(viewers);
        var second = await ReadAllAsync(viewers);

        // Assert
        Assert.Equal(1, _camera.OpenCount);
        Assert.True(Assert.Single(first.Distinct(ReferenceEqualityComparer.Instance)) is VideoFrame { IsKeyFrame: true });
        Assert.Single(second.Distinct(ReferenceEqualityComparer.Instance));
        Assert.Equal(("avc1.4d0032", 640, 360), (viewers[0].Format.Codec, viewers[0].Format.Width, viewers[0].Format.Height));
        Assert.Equal([[7, 1], [8, 1]], viewers[0].Format.ParameterSets.Select(set => set.ToArray()));
        Assert.Equal([(true, null)], _camera.Changes);
    }

    [Fact]
    public async Task WhenViewerJoinsBetweenKeyFrames_ThenItStartsAtTheNextOne()
    {
        // Arrange
        var (first, connection) = await _camera.StartAsync();

        // Act
        var second = await _camera.OpenViewerAsync();
        connection.Send(1);
        connection.Send(2, isKeyFrame: true);

        // Assert
        Assert.True((await second.ReadAsync()).IsKeyFrame);
        Assert.False((await first.ReadAsync()).IsKeyFrame);
        Assert.Equal(1, _camera.OpenCount);
    }

    [Fact]
    public async Task WhenLastViewerLeaves_ThenConnectionClosesAfterTenSecondsAndNotBefore()
    {
        // Arrange
        var (first, connection) = await _camera.StartAsync();
        var second = await _camera.OpenViewerAsync();
        await first.DisposeAsync();
        _camera.Clock.Advance(IdleTimeout);
        await SendAndWaitAsync(connection);

        // Act
        await second.DisposeAsync();
        _camera.Clock.Advance(IdleTimeout - Instant);
        await SendAndWaitAsync(connection);
        var countBefore = _camera.ConnectionCount;
        _camera.Clock.Advance(Instant);
        connection.Send(1);

        // Assert
        Assert.Equal(1, countBefore);
        await _camera.WaitForClosedConnectionAsync();
        await AsyncTestHelpers.WaitUntilAsync(() => _camera.Changes.Count == 2);
        Assert.Equal([(true, null), (false, null)], _camera.Changes);
        Assert.Equal(1, _camera.OpenCount);
    }

    [Fact]
    public async Task WhenViewerComesBackInTime_ThenItUsesTheOpenConnection()
    {
        // Arrange
        var (first, connection) = await _camera.StartAsync();
        await first.DisposeAsync();
        _camera.Clock.Advance(IdleTimeout - Instant);

        // Act
        var second = await _camera.OpenViewerAsync();
        await SendAndWaitAsync(connection);
        _camera.Clock.Advance(IdleTimeout);
        await SendAndWaitAsync(connection);

        // Assert
        Assert.True((await second.ReadAsync()).IsKeyFrame);
        Assert.Equal(1, _camera.OpenCount);
    }

    [Fact]
    public async Task WhenViewerComesWhileConnectionCloses_ThenNextOneOpensOnlyAfterwards()
    {
        // Arrange
        var closing = new TaskCompletionSource();
        _camera.Closing = closing.Task;
        var (first, connection) = await _camera.StartAsync();
        await first.DisposeAsync();
        _camera.Clock.Advance(IdleTimeout);
        connection.Send(1);
        await AsyncTestHelpers.WaitUntilAsync(() => _camera.Stream.GetNextKeyFrameAsync().IsCompleted);

        // Act
        var opening = _camera.OpenViewerAsync();
        var countBefore = _camera.OpenCount;
        closing.SetResult();
        (await _camera.WaitForConnectionAsync(2)).Send(0, isKeyFrame: true);

        // Assert
        Assert.True((await (await opening).ReadAsync()).IsKeyFrame);
        Assert.Equal((1, 1), (countBefore, _camera.MostConnections));
    }

    [Theory]
    [InlineData(61, 2)]
    [InlineData(5, 4 * 1024 * 1024)]
    public async Task WhenViewerIsTooSlow_ThenItContinuesAtTheNextKeyFrameAndOthersMissNothing(int count, int size)
    {
        // Arrange
        var (fast, connection) = await _camera.StartAsync();
        var slow = await _camera.OpenViewerAsync();

        // Act
        var fastFrames = new List<uint>();
        for (var index = 1u; index <= count; index++)
        {
            await SendAsync(index, isKeyFrame: index == 1, size);
        }

        await SendAsync(100, isKeyFrame: false);
        await SendAsync(101, isKeyFrame: true);
        await SendAsync(102, isKeyFrame: false);

        // Assert
        Assert.Equal(count + 3, fastFrames.Count);
        Assert.True((await slow.ReadAsync()).IsKeyFrame);
        Assert.Equal(fastFrames[^1], GetTimestamp(await slow.ReadAsync()));

        async Task SendAsync(uint timestamp, bool isKeyFrame, int size = 2)
        {
            connection.Send(timestamp, isKeyFrame, size);
            fastFrames.Add(GetTimestamp(await fast.ReadAsync()));
        }
    }

    [Fact]
    public async Task WhenSixtyFramesWait_ThenNoneIsDropped()
    {
        // Arrange
        var (fast, connection) = await _camera.StartAsync();
        var slow = await _camera.OpenViewerAsync();

        // Act
        for (var index = 1u; index <= 60; index++)
        {
            connection.Send(index, isKeyFrame: index == 1);
            await fast.ReadAsync();
        }

        // Assert
        var timestamps = new List<uint>();
        for (var index = 0; index < 60; index++)
        {
            timestamps.Add(GetTimestamp(await slow.ReadAsync()));
        }

        Assert.Equal(Enumerable.Range(0, 60).Select(index => timestamps[0] + (uint)index), timestamps);
    }

    [Fact]
    public async Task WhenConnectionIsLost_ThenItIsRetriedWithGrowingDelaysUntilTheViewerSeesVideoAgain()
    {
        // Arrange
        var (viewer, connection) = await _camera.StartAsync();
        _camera.Opening = _ => throw new CameraException("The camera did not answer.");

        // Act
        connection.Lose();
        foreach (var seconds in new[] { 1, 2, 4, 8, 15, 15, 15 })
        {
            await AdvanceByRetryDelayAsync(seconds);
        }

        await WaitForRetryDelayAsync(15);

        // Assert
        var reading = viewer.ReadAsync();
        Assert.False(reading.IsCompleted);
        Assert.Equal((false, "The connection is lost."), _camera.Changes[1]);
        Assert.All(_camera.Changes.Skip(2), change => Assert.Equal((false, "The camera did not answer."), change));

        // The next loss starts again with the shortest delay, when the video has played for long enough.
        var count = _camera.OpenCount;
        _camera.Opening = null;
        await AdvanceByRetryDelayAsync(15);
        connection = await _camera.WaitForConnectionAsync(count + 1);
        connection.Send(0, isKeyFrame: true);
        Assert.True((await reading).IsKeyFrame);
        Assert.Equal((true, null), _camera.Changes[^1]);
        await PlayForLongEnoughAsync(viewer, connection);
        connection.Lose();
        await AdvanceByRetryDelayAsync(1);
        Assert.Equal(1, _camera.MostConnections);
    }

    [Fact]
    public async Task WhenConnectionsAreLostSoonAfterTheirFirstPicture_ThenDelaysGrowAndProblemStaysFromTheSecondOnUntilOnePlaysOn()
    {
        // Arrange
        var (viewer, connection) = await _camera.StartAsync();

        // Act
        foreach (var seconds in new[] { 1, 2, 4, 8, 15, 15 })
        {
            connection.Lose();
            await AdvanceByRetryDelayAsync(seconds);
            connection = await _camera.WaitForConnectionAsync(_camera.OpenCount);
            connection.Send(0, isKeyFrame: true);
            await viewer.ReadAsync();
        }

        // Assert
        Assert.Equal([(true, null), (false, "The connection is lost."), (true, null)], _camera.Changes.Take(3));
        Assert.All(_camera.Changes.Skip(3), change => Assert.Equal("The connection is lost.", change.Problem));

        await PlayForLongEnoughAsync(viewer, connection);
        Assert.Equal((true, null), _camera.Changes[^1]);
        connection.Lose();
        await AdvanceByRetryDelayAsync(1);
    }

    [Fact]
    public async Task WhenVideoClosesAfterItWasLostTwice_ThenProblemDoesNotStay()
    {
        // Arrange
        var (viewer, connection) = await _camera.StartAsync();
        foreach (var seconds in new[] { 1, 2 })
        {
            connection.Lose();
            await AdvanceByRetryDelayAsync(seconds);
            connection = await _camera.WaitForConnectionAsync(_camera.OpenCount);
            connection.Send(0, isKeyFrame: true);
            await viewer.ReadAsync();
        }

        Assert.Equal((true, "The connection is lost."), _camera.Changes[^1]);

        // Act
        await viewer.DisposeAsync();
        _camera.Clock.Advance(IdleTimeout);
        connection.Send(1);
        await AsyncTestHelpers.WaitUntilAsync(() => _camera.Changes[^1] == (false, null));

        // Assert
        Assert.Equal((true, null), _camera.Changes[^2]);
    }

    [Fact]
    public async Task WhenOpeningFails_ThenAllWhoWaitGetTheFailureAndNextAttemptWaitsForItsTime()
    {
        // Arrange
        var answer = new TaskCompletionSource();
        _camera.Opening = _ => answer.Task;
        var openings = Enumerable.Range(0, 3).Select(_ => _camera.OpenViewerAsync()).ToArray();

        // Act
        answer.SetException(new CameraException("The camera did not answer."));
        var failures = await Task.WhenAll(openings.Select(opening => Assert.ThrowsAsync<CameraException>(() => opening)));
        var early = await Assert.ThrowsAsync<CameraException>(() => _camera.OpenViewerAsync());

        // Assert
        Assert.All(failures.Append(early), failure => Assert.Equal("The camera did not answer.", failure.Message));
        Assert.Equal(1, _camera.OpenCount);
        Assert.Equal([(false, "The camera did not answer.")], _camera.Changes);

        _camera.Clock.Advance(TimeSpan.FromSeconds(1));
        await Assert.ThrowsAsync<CameraException>(() => _camera.OpenViewerAsync());
        Assert.Equal(2, _camera.OpenCount);
        _camera.Clock.Advance(TimeSpan.FromSeconds(1));
        await Assert.ThrowsAsync<CameraException>(() => _camera.OpenViewerAsync());
        Assert.Equal(2, _camera.OpenCount);
    }

    [Fact]
    public async Task WhenLoginIsRefusedWhileViewerWatches_ThenItIsRepeatedOnlyEveryMinute()
    {
        // Arrange
        var (_, connection) = await _camera.StartAsync();
        _camera.Opening = _ => throw new CameraException("The camera refused the login.") { IsLoginRefused = true };

        // Act
        connection.Lose();

        // Assert
        await AdvanceByRetryDelayAsync(1);
        await AdvanceByRetryDelayAsync(60);
        await AdvanceByRetryDelayAsync(60);
        await WaitForRetryDelayAsync(60);

        _camera.Opening = _ => throw new CameraException("The camera did not answer.");
        await AdvanceByRetryDelayAsync(60);
        await AdvanceByRetryDelayAsync(15);
    }

    [Fact]
    public async Task WhenViewersComeBackAfterARefusedLogin_ThenTheyGetItsMessageWithoutAnotherLoginForAMinute()
    {
        // Arrange
        _camera.Opening = _ => throw new CameraException("The camera refused the login.") { IsLoginRefused = true };
        await Assert.ThrowsAsync<CameraException>(() => _camera.OpenViewerAsync());
        await WaitForRetryDelayAsync(60);

        // Act, like a browser that connects again every 2 seconds
        for (var second = 2; second < 60; second += 2)
        {
            _camera.Clock.Advance(TimeSpan.FromSeconds(2));
            var failure = await Assert.ThrowsAsync<CameraException>(() => _camera.OpenViewerAsync());
            Assert.Equal("The camera refused the login.", failure.Message);
        }

        // Assert
        Assert.Equal(1, _camera.OpenCount);
        _camera.Clock.Advance(TimeSpan.FromSeconds(2));
        await Assert.ThrowsAsync<CameraException>(() => _camera.OpenViewerAsync());
        Assert.Equal(2, _camera.OpenCount);
    }

    [Fact]
    public async Task WhenLastViewerLeavesWhileConnectionIsLost_ThenItIsNotRetried()
    {
        // Arrange
        var (viewer, connection) = await _camera.StartAsync();
        connection.Lose();
        await WaitForRetryDelayAsync(1);

        // Act
        await viewer.DisposeAsync();
        _camera.Clock.Advance(TimeSpan.FromSeconds(1));

        // Assert
        await AssertNoMoreAttemptsAsync(1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenNoPictureArrivesFor15Seconds_ThenConnectionFails(bool isOpen)
    {
        // Arrange
        Task<TestVideoViewer>? opening = null;
        if (isOpen)
        {
            await _camera.StartAsync();
        }
        else
        {
            opening = _camera.OpenViewerAsync();
            await _camera.WaitForConnectionAsync();
        }

        // Act
        _camera.Clock.Advance(TimeSpan.FromSeconds(15) - Instant);
        var changesBefore = _camera.Changes.Where(change => change.Problem is not null).ToArray();
        _camera.Clock.Advance(Instant);

        // Assert
        await _camera.WaitForClosedConnectionAsync();
        await AsyncTestHelpers.WaitUntilAsync(() => _camera.Changes.Count > (isOpen ? 1 : 0));
        Assert.Empty(changesBefore);
        Assert.Equal((false, PictureTimeoutMessage), _camera.Changes[^1]);
        if (opening is not null)
        {
            var failure = await Assert.ThrowsAsync<CameraException>(() => opening);
            Assert.Equal(PictureTimeoutMessage, failure.Message);
        }
    }

    [Fact]
    public async Task WhenPicturesKeepArriving_ThenConnectionStays()
    {
        // Arrange
        var (viewer, connection) = await _camera.StartAsync();

        // Act
        for (var index = 1u; index <= 5; index++)
        {
            _camera.Clock.Advance(TimeSpan.FromSeconds(14));
            connection.Send(index);
            await viewer.ReadAsync();
        }

        // Assert
        Assert.Equal((1, 1), (_camera.OpenCount, _camera.ConnectionCount));
    }

    [Fact]
    public async Task WhenConnectionIsReplacedAndTimestampStartsOver_ThenTimesOnlyIncrease()
    {
        // Arrange
        var (viewer, connection) = await _camera.StartAsync();
        var times = new List<TimeSpan>();

        // Act
        await ReadAsync(uint.MaxValue - 5);
        await ReadAsync(3);
        connection.Lose();
        await AdvanceByRetryDelayAsync(1);
        connection = await _camera.WaitForConnectionAsync(2);
        await ReadAsync(1);
        await ReadAsync(6001);

        // Assert
        Assert.Equal(times.Order().Distinct(), times);
        Assert.Equal([0, 1, 0.067], times.Zip(times.Skip(1), (before, after) => Math.Round((after - before).TotalSeconds, 3)));

        async Task ReadAsync(uint timestamp)
        {
            connection.Send(timestamp, isKeyFrame: true);
            times.Add((await viewer.ReadAsync()).Timestamp);
        }
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(2, false)]
    public async Task WhenFormatAfterReconnectIsAnotherOne_ThenViewersEndAndOpenAgainWithoutAnotherConnection(byte format, bool isSame)
    {
        // Arrange
        var (viewer, connection) = await _camera.StartAsync();
        _camera.Format = TestVideoCamera.CreateFormat(format);
        connection.Lose();
        await AdvanceByRetryDelayAsync(1);
        connection = await _camera.WaitForConnectionAsync(2);

        // Act
        connection.Send(0, isKeyFrame: true);
        var frame = await viewer.TryReadAsync();

        // Assert
        Assert.Equal(isSame, frame is not null);
        var next = await _camera.OpenViewerAsync();
        connection.Send(1, isKeyFrame: true);
        await next.ReadAsync();
        Assert.Equal([7, format], next.Format.ParameterSets[0].ToArray());
        Assert.Equal(2, _camera.OpenCount);
    }

    [Fact]
    public async Task WhenStreamIsStoppedDuringOpening_ThenOpeningFailsAndConnectionEnds()
    {
        // Arrange
        var closing = new TaskCompletionSource();
        _camera.Closing = closing.Task;
        var opening = _camera.OpenViewerAsync();
        await _camera.WaitForConnectionAsync();

        // Act
        _camera.Stop();

        // Assert
        var failure = await Assert.ThrowsAsync<CameraException>(() => opening);
        Assert.Equal(StoppedMessage, failure.Message);
        closing.SetResult();
        await _camera.WaitForClosedConnectionAsync();
        await AssertNoMoreAttemptsAsync(1);
    }

    [Theory]
    [InlineData("playing")]
    [InlineData("retry")]
    [InlineData("idle")]
    public async Task WhenStreamIsStopped_ThenViewersEndBeforeConnectionIsClosed(string phase)
    {
        // Arrange
        var closing = new TaskCompletionSource();
        _camera.Closing = closing.Task;
        var (viewer, connection) = await _camera.StartAsync();
        if (phase == "retry")
        {
            closing.SetResult();
            connection.Lose();
            await WaitForRetryDelayAsync(1);
        }
        else if (phase == "idle")
        {
            await viewer.DisposeAsync();
        }

        // Act
        _camera.Stop();

        // Assert
        Assert.Null(await viewer.TryReadAsync());
        closing.TrySetResult();
        await _camera.WaitForClosedConnectionAsync();
        var failure = await Assert.ThrowsAsync<CameraException>(() => _camera.OpenViewerAsync());
        Assert.Equal(StoppedMessage, failure.Message);
        _camera.Clock.Advance(TimeSpan.FromMinutes(1));
        await AssertNoMoreAttemptsAsync(1);
    }

    [Fact]
    public async Task WhenViewerCancelsDuringOpening_ThenOthersAreNotDisturbed()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        var canceled = _camera.OpenViewerAsync(cancellation.Token);
        var other = _camera.OpenViewerAsync();
        var connection = await _camera.WaitForConnectionAsync();

        // Act
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => canceled);
        connection.Send(0, isKeyFrame: true);

        // Assert
        Assert.True((await (await other).ReadAsync()).IsKeyFrame);
        Assert.Equal(1, _camera.OpenCount);
    }

    [Fact]
    public async Task WhenOnlyViewerCancelsDuringOpening_ThenConnectionClosesAfterTenSeconds()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        var opening = _camera.OpenViewerAsync(cancellation.Token);
        var connection = await _camera.WaitForConnectionAsync();
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => opening);

        // Act
        _camera.Clock.Advance(IdleTimeout);
        connection.Send(0, isKeyFrame: true);

        // Assert
        await _camera.WaitForClosedConnectionAsync();
        Assert.Equal(1, _camera.OpenCount);
    }

    [Fact]
    public async Task WhenViewerLeavesWhileItReads_ThenItsReaderEnds()
    {
        // Arrange
        var (viewer, _) = await _camera.StartAsync();
        var reading = viewer.TryReadAsync();

        // Act
        await viewer.DisposeAsync();

        // Assert
        Assert.Null(await reading);
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 3)]
    public async Task WhenVideoOfAViewerEndsWhileFramesWait_ThenOnlyLeavingDropsThem(bool isLeaving, int expectedCount)
    {
        // Arrange
        var (fast, connection) = await _camera.StartAsync();
        var viewer = await _camera.OpenViewerAsync();
        for (var index = 1u; index <= 3; index++)
        {
            connection.Send(index, isKeyFrame: true);
            await fast.ReadAsync();
        }

        // Act
        if (isLeaving)
        {
            await viewer.DisposeAsync();
        }
        else
        {
            _camera.Stop();
            await fast.TryReadAsync();
        }

        // Assert
        var count = 0;
        while (await viewer.TryReadAsync() is not null)
        {
            count++;
        }

        Assert.Equal(expectedCount, count);
    }

    [Fact]
    public async Task WhenTokenIsCanceledAlready_ThenConnectionIsNeitherOpenedNorKeptOpen()
    {
        // Arrange
        var canceled = new CancellationToken(canceled: true);

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _camera.OpenViewerAsync(canceled));
        await AssertNoMoreAttemptsAsync(0);

        var (viewer, connection) = await _camera.StartAsync();
        await viewer.DisposeAsync();
        _camera.Clock.Advance(IdleTimeout);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _camera.OpenViewerAsync(canceled));
        connection.Send(1);
        await _camera.WaitForClosedConnectionAsync();
    }

    [Fact]
    public async Task WhenOpeningFailsUnexpectedly_ThenFailureNamesOnlyTheCamera()
    {
        // Arrange
        _camera.Opening = _ => throw new InvalidOperationException("secret");

        // Act
        var failure = await Assert.ThrowsAsync<CameraException>(() => _camera.OpenViewerAsync());

        // Assert
        Assert.Equal("The camera at 192.168.1.123:554 cannot be played.", failure.Message);
        Assert.Equal([(false, failure.Message)], _camera.Changes);
    }

    [Fact]
    public async Task WhenKeyFrameIsAskedFor_ThenOnlyAnOpenConnectionDeliversItAndIsNotKeptOpen()
    {
        // Arrange
        var closed = _camera.Stream.GetNextKeyFrameAsync();
        var (viewer, connection) = await _camera.StartAsync();
        await viewer.DisposeAsync();

        // Act
        var first = _camera.Stream.GetNextKeyFrameAsync();
        connection.Send(1);
        connection.Send(2, isKeyFrame: true);
        var picture = await first.WaitAsync(TestTimeouts.Default);
        var second = _camera.Stream.GetNextKeyFrameAsync();
        _camera.Clock.Advance(IdleTimeout);
        connection.Send(3);

        // Assert
        Assert.Null(await closed);
        Assert.Equal((connection.Format, 2u), (picture!.Value.Format, picture.Value.Frame.Timestamp));
        Assert.Null(await second.WaitAsync(TestTimeouts.Default));
        await _camera.WaitForClosedConnectionAsync();
    }

    [Fact]
    public async Task WhenViewersJoinAndLeaveInParallel_ThenNoConnectionRemains()
    {
        // Act
        var watching = Task.Run(WatchAsync);
        while (!watching.IsCompleted)
        {
            await PlayAsync();
        }

        await watching;
        await AsyncTestHelpers.WaitUntilAsync(() =>
        {
            _ = PlayAsync();
            return _camera.ConnectionCount == 0 && _camera.Changes is { Count: > 0 } changes && !changes[^1].IsStreaming;
        });

        // Assert
        Assert.True(_camera.OpenCount >= 50, "The connection did not close between the rounds.");
        Assert.All(_camera.Changes, change => Assert.Null(change.Problem));
        Assert.Equal(1, _camera.MostConnections);
        await AssertNoMoreAttemptsAsync(_camera.OpenCount);
    }

    /// <summary>Sends a key frame and lets time pass, but only while pictures arrive.</summary>
    // The limit without a picture must not expire here: the stream extends it at the same moment, and the timers of the fake
    // clock are not made for two threads. The next picture can have extended it already, so two steps are below the limit.
    private async Task PlayAsync()
    {
        var keyFrame = _camera.Stream.GetNextKeyFrameAsync();
        _camera.LatestConnection?.Send(0, isKeyFrame: true);
        if (await keyFrame.WaitAsync(TestTimeouts.Default) is not null)
        {
            _camera.Clock.Advance(IdleTimeout / 2);
        }

        await Task.Yield();
    }

    private async Task WatchAsync()
    {
        for (var round = 0; round < 200; round++)
        {
            await Task.WhenAll(Enumerable.Range(round, 8).Select(index => Task.Run(() => JoinAndLeaveAsync(index))));

            // The next viewers come after the connection closed, or at any moment before.
            for (var turn = 0; round % 4 == 0 ? _camera.ConnectionCount > 0 : turn < round; turn++)
            {
                await Task.Yield();
            }
        }
    }

    private async Task JoinAndLeaveAsync(int index)
    {
        using var cancellation = new CancellationTokenSource();
        if (index % 5 == 0)
        {
            cancellation.CancelAfter(TimeSpan.FromMilliseconds(index % 3));
        }

        try
        {
            await using var viewer = await _camera.OpenViewerAsync(cancellation.Token);
            if (index % 2 == 0)
            {
                await viewer.TryReadAsync();
            }
        }
        catch (OperationCanceledException)
        {
            // The viewer gave up.
        }
    }

    /// <summary>Sends a key frame and waits until it was passed on, also when nobody watches.</summary>
    private async Task SendAndWaitAsync(TestVideoConnection connection)
    {
        var keyFrame = _camera.Stream.GetNextKeyFrameAsync();
        connection.Send(0, isKeyFrame: true);
        Assert.NotNull(await keyFrame.WaitAsync(TestTimeouts.Default));
    }

    /// <summary>Lets the connection play for 15 seconds, with a picture in between.</summary>
    private async Task PlayForLongEnoughAsync(TestVideoViewer viewer, TestVideoConnection connection)
    {
        foreach (var seconds in new[] { 10, 5 })
        {
            _camera.Clock.Advance(TimeSpan.FromSeconds(seconds));
            connection.Send(0, isKeyFrame: true);
            await viewer.ReadAsync();
        }
    }

    private Task WaitForRetryDelayAsync(int seconds) => AsyncTestHelpers.WaitUntilAsync(
        () => _camera.Clock.TimerCount == 2 * _camera.OpenCount && _camera.Clock.DueTimes[^1] == TimeSpan.FromSeconds(seconds),
        () => $"Timers: {string.Join(", ", _camera.Clock.DueTimes)}",
        pollInterval: TimeSpan.FromMilliseconds(5));

    /// <summary>Waits for the pause after a failure and checks that the next attempt starts exactly at its end.</summary>
    private async Task AdvanceByRetryDelayAsync(int seconds)
    {
        await WaitForRetryDelayAsync(seconds);
        var count = _camera.OpenCount;
        _camera.Clock.Advance(TimeSpan.FromSeconds(seconds) - Instant);
        Assert.Equal(2 * count, _camera.Clock.TimerCount);
        _camera.Clock.Advance(Instant);
        await AsyncTestHelpers.WaitUntilAsync(() => _camera.OpenCount == count + 1, pollInterval: TimeSpan.FromMilliseconds(5));
    }

    private Task AssertNoMoreAttemptsAsync(int count) => Assert.ThrowsAsync<TimeoutException>(
        () => AsyncTestHelpers.WaitUntilAsync(() => _camera.OpenCount > count, TimeSpan.FromMilliseconds(300)));

    private static Task<VideoFrame[]> ReadAllAsync(IEnumerable<TestVideoViewer> viewers) =>
        Task.WhenAll(viewers.Select(viewer => viewer.ReadAsync()));

    private static uint GetTimestamp(VideoFrame frame) => (uint)Math.Round(frame.Timestamp.TotalSeconds * 90000);
}
