using System.Text;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.Cameras.Abstractions.Video;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.RtspCameras.Tests.Testing;
using Namotion.Interceptor;
using Namotion.Interceptor.Hosting;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Transactions;

namespace Namotion.Devices.RtspCameras.Tests.Streaming;

public class RtspCameraLiveTests
{
    [Fact]
    public async Task WhenVideoIsWatchedInBothResolutions_ThenEachAddressHasOneConnection()
    {
        // Arrange
        await using var server = new TestRtspServer { Username = "viewer", Password = "secret" };
        var camera = await StartAsync(server, server.LowResolutionUrl);

        // Act
        var viewers = await Task.WhenAll(Enumerable.Range(0, 10).Select(index => OpenAsync(camera, index % 2 == 0 ? VideoResolution.Full : VideoResolution.Low)));
        var frames = await Task.WhenAll(viewers.Select(viewer => viewer.ReadAsync()));

        // Assert
        Assert.Equal(2, server.ConnectionCount);
        Assert.All(frames, frame => Assert.True(frame.IsKeyFrame));
        Assert.StartsWith("avc1.64", viewers[0].Format.Codec, StringComparison.Ordinal);
        Assert.StartsWith("avc1.42", viewers[1].Format.Codec, StringComparison.Ordinal);
        Assert.Equal([(byte)7, (byte)8], viewers[0].Format.ParameterSets.Select(set => (byte)(set.Span[0] & 0x1F)));
        Assert.Equal((640, 360), (viewers[0].Format.Width, viewers[0].Format.Height));
        Assert.True(camera.IsStreaming);
        Assert.Equal((ServiceStatus.Running, null), (camera.Status, camera.StatusMessage));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenThereIsOnlyOneAddress_ThenBothResolutionsShareItsConnection(bool isEnteredTwice)
    {
        // Arrange
        await using var server = new TestRtspServer();
        var camera = await StartAsync(server, isEnteredTwice ? server.Url : null);

        // Act
        await OpenAsync(camera);
        await OpenAsync(camera, VideoResolution.Low);

        // Assert
        Assert.Equal(1, server.ConnectionCount);
    }

    [Theory]
    [InlineData(VideoResolution.Full, 1)]
    [InlineData(VideoResolution.Low, 2)]
    public async Task WhenImageIsCapturedDuringVideo_ThenOnlyAnotherAddressNeedsAnotherConnection(VideoResolution resolution, int connectionCount)
    {
        // Arrange
        await using var server = new TestRtspServer();
        var camera = await StartAsync(server, server.LowResolutionUrl, resolution);
        var viewer = await OpenAsync(camera);

        // Act
        var image = await CaptureAsync(camera);

        // Assert
        Assert.NotNull(image);
        Assert.Same(image, camera.LatestImage);
        Assert.Equal(connectionCount, server.ConnectionCount);
        await viewer.ReadAsync();
    }

    [Fact]
    public async Task WhenLastViewerLeaves_ThenCapturesUseTheConnectionButDoNotKeepItOpen()
    {
        // Arrange
        var clock = new TestClock();
        await using var server = new TestRtspServer();
        var camera = await StartAsync(server, timeProvider: clock);
        var viewer = await OpenAsync(camera);
        await viewer.DisposeAsync();

        // Act, where each capture also shows that packets still arrive, because the clock would end the connection without them
        for (var index = 0; index < 3; index++)
        {
            clock.Advance(TimeSpan.FromSeconds(3));
            await CaptureAsync(camera);
        }

        var countBefore = (server.ConnectionCount, server.OpenConnectionCount, camera.IsStreaming);
        clock.Advance(TimeSpan.FromSeconds(1));

        // Assert
        Assert.Equal((1, 1, true), countBefore);
        await WaitForClosedConnectionsAsync(server);
        await AsyncTestHelpers.WaitUntilAsync(() => !camera.IsStreaming);
        Assert.Equal((ServiceStatus.Running, null), (camera.Status, camera.StatusMessage));
        Assert.Equal(1, server.ConnectionCount);
    }

    [Fact]
    public async Task WhenIdleTimeoutIsConfigured_ThenConnectionClosesAfterIt()
    {
        // Arrange
        var clock = new FakeTimeProvider();
        await using var server = new TestRtspServer();
        var camera = await StartAsync(server, timeProvider: clock);
        camera.StreamIdleTimeout = TimeSpan.FromSeconds(2);
        await camera.ApplyConfigurationAsync(CancellationToken.None);
        var viewer = await OpenAsync(camera);

        // Act
        await viewer.DisposeAsync();
        clock.Advance(TimeSpan.FromSeconds(2));

        // Assert
        await WaitForClosedConnectionsAsync(server);
        await AsyncTestHelpers.WaitUntilAsync(() => !camera.IsStreaming);
    }

    [Fact]
    public async Task WhenVideoEndsWhileCaptureWaitsForItsKeyFrame_ThenCaptureConnectsItself()
    {
        // Arrange, with a camera that sends one key frame per connection
        var clock = new TimerRecordingTimeProvider();
        await using var server = new TestRtspServer { PlayInstead = CreatePictures() };
        var camera = await StartAsync(server, timeProvider: clock);
        await OpenAsync(camera);
        var capture = CaptureAsync(camera);
        await AsyncTestHelpers.WaitUntilAsync(() => clock.DueTimes.Count(dueTime => dueTime == TimeSpan.FromSeconds(15)) == 2);
        await Assert.ThrowsAsync<TimeoutException>(() => AsyncTestHelpers.WaitUntilAsync(() => server.ConnectionCount > 1, TimeSpan.FromMilliseconds(300)));

        // Act
        server.DropConnections();

        // Assert
        Assert.Same(await capture, camera.LatestImage);
        Assert.NotNull(camera.LatestImage);
        Assert.Equal(2, server.ConnectionCount);
    }

    [Fact]
    public async Task WhenSubscriberOfTheStateThrows_ThenItIsLoggedAndVideoPlays()
    {
        // Arrange
        await using var server = new TestRtspServer();
        var logger = new RecordingLogger<RtspCamera>();
        var camera = await StartAsync(server, logger: logger);
        var problem = new InvalidOperationException("The subscriber failed.");
        camera.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(RtspCamera.IsStreaming))
            {
                throw problem;
            }
        };

        // Act
        var viewer = await OpenAsync(camera);

        // Assert
        Assert.True((await viewer.ReadAsync()).IsKeyFrame);
        Assert.Same(problem, Assert.Single(logger.Entries).Exception);
        server.DropConnections();
        await AsyncTestHelpers.WaitUntilAsync(() => logger.Entries.Count > 1);
        Assert.All(logger.Entries, entry => Assert.Same(problem, entry.Exception));
    }

    [Fact]
    public async Task WhenOnlyImagesAreCaptured_ThenCameraDoesNotStream()
    {
        // Arrange
        await using var server = new TestRtspServer();
        var camera = await StartAsync(server);

        // Act
        await CaptureAsync(camera);

        // Assert
        Assert.False(camera.IsStreaming);
        await WaitForClosedConnectionsAsync(server);
    }

    [Fact]
    public async Task WhenConnectionIsLost_ThenViewerContinuesAfterReconnect()
    {
        // Arrange
        var clock = new TimerRecordingTimeProvider();
        await using var server = new TestRtspServer();
        var logger = new RecordingLogger<RtspCamera>();
        var camera = await StartAsync(server, timeProvider: clock, logger: logger);
        var viewer = await OpenAsync(camera);
        var before = await viewer.ReadAsync();

        // Act
        server.DropConnections();
        await clock.WaitForTimerAsync(TimeSpan.FromSeconds(1));
        var lost = (camera.IsStreaming, camera.Status, camera.StatusMessage);
        clock.Advance(TimeSpan.FromSeconds(1));

        // Assert
        Assert.Equal((false, ServiceStatus.Unavailable, server.GetMessage("stopped sending video.")), lost);
        Assert.Equal([server.GetMessage("stopped sending video.")], logger.Warnings);
        await AsyncTestHelpers.WaitUntilAsync(() => (camera.IsStreaming, camera.Status, camera.StatusMessage) == (true, ServiceStatus.Running, null));
        VideoFrame after;
        do
        {
            after = await viewer.ReadAsync();
            Assert.True(after.Timestamp > before.Timestamp);
            before = after;
        }
        while (!after.IsKeyFrame);

        Assert.Equal(2, server.ConnectionCount);
    }

    [Fact]
    public async Task WhenVideoAlwaysFailsAfterItsFirstPicture_ThenFewConnectionsAreOpenedAndTheProblemStays()
    {
        // Arrange
        var clock = new TimerRecordingTimeProvider();
        await using var server = new TestRtspServer { PlayInstead = [.. CreatePictures(), TestRtspServer.CreatePacket([24, 0x10, 0, 0x65, 0x88], 3)] };
        var logger = new RecordingLogger<RtspCamera>();
        var camera = await StartAsync(server, timeProvider: clock, logger: logger);
        var statuses = new List<ServiceStatus> { camera.Status };
        camera.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(RtspCamera.Status) && camera.Status != statuses[^1])
            {
                statuses.Add(camera.Status);
            }
        };

        // Act, for one minute
        await OpenAsync(camera);
        foreach (var seconds in new[] { 1, 2, 4, 8, 15, 15, 15 })
        {
            var count = server.ConnectionCount;
            await AsyncTestHelpers.WaitUntilAsync(() => clock.DueTimes[^1] == TimeSpan.FromSeconds(seconds));
            clock.Advance(TimeSpan.FromSeconds(seconds));
            await AsyncTestHelpers.WaitUntilAsync(() => server.ConnectionCount == count + 1);
        }

        // Assert
        Assert.Equal(2, logger.Warnings.Count());
        Assert.Equal([ServiceStatus.Running, ServiceStatus.Unavailable, ServiceStatus.Running, ServiceStatus.Unavailable], statuses);
        Assert.Equal(8, server.ConnectionCount);
    }

    [Fact]
    public async Task WhenPasswordIsWrong_ThenItIsSentOnlyOnceAMinuteAndACorrectedOneAtOnce()
    {
        // Arrange
        var clock = new TimerRecordingTimeProvider();
        await using var server = new TestRtspServer { Username = "viewer", Password = "secret" };
        var camera = await StartAsync(server, timeProvider: clock);
        camera.Password = "wrong";
        await camera.ApplyConfigurationAsync(CancellationToken.None);

        // Act
        await Assert.ThrowsAsync<CameraException>(() => OpenAsync(camera));
        await AsyncTestHelpers.WaitUntilAsync(
            () => clock.DueTimes[^1] == TimeSpan.FromSeconds(60), () => $"Timers: {string.Join(", ", clock.DueTimes)}");
        clock.Advance(TimeSpan.FromSeconds(59));
        await Assert.ThrowsAsync<CameraException>(() => OpenAsync(camera));

        // Assert
        Assert.Equal(1, server.ConnectionCount);
        Assert.Single(server.ReceivedAuthorizations);

        camera.Password = server.Password;
        await camera.ApplyConfigurationAsync(CancellationToken.None);
        var viewer = await OpenAsync(camera);
        Assert.True((await viewer.ReadAsync()).IsKeyFrame);
        Assert.Equal(2, server.ConnectionCount);
    }

    [Fact]
    public async Task WhenKeyFramesAreRareDuringVideo_ThenCaptureConnectsItselfAfterFiveSeconds()
    {
        // Arrange, with a camera that sends one key frame per connection
        var clock = new TimerRecordingTimeProvider();
        await using var server = new TestRtspServer { PlayInstead = CreatePictures() };
        var camera = await StartAsync(server, timeProvider: clock);
        await OpenAsync(camera);

        // Act
        var capture = CaptureAsync(camera);
        await clock.WaitForTimerAsync(TimeSpan.FromSeconds(5));
        clock.Advance(TimeSpan.FromSeconds(5));

        // Assert
        Assert.NotNull(await capture);
        Assert.Equal(2, server.ConnectionCount);
        Assert.Equal((ServiceStatus.Running, null), (camera.Status, camera.StatusMessage));
        Assert.True(camera.IsStreaming);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhenSubscriberThrowsWhileSettingsAreReplaced_ThenCameraIsStillUsable(bool isChanged)
    {
        // Arrange
        await using var server = new TestRtspServer();
        var camera = await StartAsync(server);
        await OpenAsync(camera);
        var isThrowing = true;
        camera.PropertyChanged += (_, args) =>
        {
            if (isThrowing && args.PropertyName == nameof(RtspCamera.IsStreaming))
            {
                isThrowing = false;
                throw new InvalidOperationException("The subscriber failed.");
            }
        };

        // Act
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await (isChanged ? camera.ApplyConfigurationAsync(CancellationToken.None) : camera.StopAsync(CancellationToken.None)));

        // Assert
        Assert.Equal(isChanged ? ServiceStatus.Running : ServiceStatus.Stopped, camera.Status);
        Assert.False(camera.IsStreaming);
        if (isChanged)
        {
            Assert.NotNull(await CaptureAsync(camera));
        }
    }

    [Fact]
    public async Task WhenSubscriberThrowsOnTheMessageWhileCameraStops_ThenStatusIsStopped()
    {
        // Arrange
        await using var server = new TestRtspServer();
        var camera = await StartAsync(server);
        camera.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(RtspCamera.StatusMessage))
            {
                throw new InvalidOperationException("The subscriber failed.");
            }
        };

        // Act
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await camera.StopAsync(CancellationToken.None));

        // Assert
        Assert.Equal(ServiceStatus.Stopped, camera.Status);
    }

    [Theory]
    [InlineData(nameof(RtspCamera.LatestImage))]
    [InlineData(nameof(RtspCamera.StatusMessage))]
    public async Task WhenSubscriberStopsCameraWhileSettingsAreReplaced_ThenCameraIsStopped(string propertyName)
    {
        // Arrange
        await using var server = new TestRtspServer();
        await using var otherServer = new TestRtspServer();
        var camera = await StartAsync(server);
        Assert.NotNull(await CaptureAsync(camera));
        var isStopping = true;
        camera.PropertyChanged += (sender, args) =>
        {
            if (isStopping && args.PropertyName == propertyName)
            {
                isStopping = false;
                _ = camera.StopAsync(CancellationToken.None);
            }
        };

        // Act
        camera.StreamUrl = otherServer.Url.AbsoluteUri;
        await camera.ApplyConfigurationAsync(CancellationToken.None);

        // Assert
        Assert.False(isStopping);
        Assert.Equal((ServiceStatus.Stopped, null), (camera.Status, camera.StatusMessage));
    }

    [Fact]
    public async Task WhenOnlyOneOfTwoAddressesWorks_ThenStatusStaysUnavailableUntilItIsRecovered()
    {
        // Arrange
        var isBroken = true;
        await using var server = new TestRtspServer();
        await using var lowServer = new TestRtspServer
        {
            AnswerInstead = _ => isBroken ? [Encoding.ASCII.GetBytes("RTSP/1.0 503 Service Unavailable\r\nCSeq: 1\r\n\r\n")] : null
        };
        var clock = new TestClock();
        var camera = await StartAsync(server, lowServer.Url, timeProvider: clock);
        var statuses = new List<ServiceStatus>();
        camera.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(RtspCamera.Status))
            {
                statuses.Add(camera.Status);
            }
        };

        // Act
        var failure = await Assert.ThrowsAsync<CameraException>(() => OpenAsync(camera, VideoResolution.Low));
        await OpenAsync(camera);
        await CaptureAsync(camera);
        clock.Advance(TimeSpan.FromSeconds(1));
        await Assert.ThrowsAsync<CameraException>(() => OpenAsync(camera, VideoResolution.Low));

        // Assert
        Assert.Equal(lowServer.GetMessage("answered with error 503."), failure.Message);
        Assert.Equal([ServiceStatus.Unavailable], statuses.Distinct());
        Assert.Equal((ServiceStatus.Unavailable, failure.Message), (camera.Status, camera.StatusMessage));
        Assert.True(camera.IsStreaming);

        isBroken = false;
        clock.Advance(TimeSpan.FromSeconds(2));
        await OpenAsync(camera, VideoResolution.Low);
        Assert.Equal((ServiceStatus.Running, null), (camera.Status, camera.StatusMessage));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhenCameraIsChangedOrStopped_ThenViewersAndConnectionEnd(bool isChanged)
    {
        // Arrange
        await using var server = new TestRtspServer();
        await using var nextServer = new TestRtspServer();
        var camera = await StartAsync(server);
        var viewer = await OpenAsync(camera);

        // Act
        camera.StreamUrl = nextServer.Url.AbsoluteUri;
        var change = isChanged ? camera.ApplyConfigurationAsync(CancellationToken.None) : camera.StopAsync(CancellationToken.None);

        // Assert
        Assert.True(change.IsCompletedSuccessfully);
        Assert.False(camera.IsStreaming);
        await ReadToEndAsync(viewer);
        await WaitForClosedConnectionsAsync(server);
        if (isChanged)
        {
            await OpenAsync(camera);
            Assert.Equal((1, 1), (server.ConnectionCount, nextServer.ConnectionCount));
            Assert.True(camera.IsStreaming);
        }
        else
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => OpenAsync(camera));
            Assert.False(camera.IsStreaming);
            Assert.Equal(ServiceStatus.Stopped, camera.Status);
        }
    }

    [Fact]
    public async Task WhenCameraIsRemoved_ThenViewersAndConnectionEnd()
    {
        // Arrange
        await using var server = new TestRtspServer();
        var services = new ServiceCollection().AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry().WithHostedServices(services);
        await using var provider = services.BuildServiceProvider();
        var handler = provider.GetRequiredService<IHostedService>();
        await handler.StartAsync(CancellationToken.None);
        var camera = new RtspCamera(NullLogger<RtspCamera>.Instance) { StreamUrl = server.Url.AbsoluteUri };
        var home = new TestHome(context) { Camera = camera };
        await AsyncTestHelpers.WaitUntilAsync(() => camera.Status == ServiceStatus.Running);
        var viewer = await OpenAsync(camera);

        // Act
        home.Camera = null;

        // Assert
        await ReadToEndAsync(viewer);
        await WaitForClosedConnectionsAsync(server);
        await AsyncTestHelpers.WaitUntilAsync(() => !camera.IsStreaming);
        await handler.StopAsync(CancellationToken.None);
    }

    [Theory]
    [InlineData(null, "No stream address is configured.")]
    [InlineData("http://127.0.0.1/stream1", "Enter an address such as rtsp://192.168.1.123:554/stream1.")]
    public async Task WhenStreamUrlIsMissingOrInvalid_ThenOpeningThrows(string? streamUrl, string message)
    {
        // Arrange
        var camera = new RtspCamera(NullLogger<RtspCamera>.Instance) { StreamUrl = streamUrl };
        await camera.StartAsync(CancellationToken.None);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => OpenAsync(camera));
        Assert.Equal(message, exception.Message);
    }

    [Theory]
    [InlineData(VideoResolution.Full)]
    [InlineData(VideoResolution.Low)]
    public async Task WhenLowResolutionUrlIsInvalid_ThenCameraHasAnError(VideoResolution resolution)
    {
        // Arrange
        await using var server = new TestRtspServer();

        // Act
        var camera = await StartAsync(server, new Uri("http://127.0.0.1/stream2"), resolution);

        // Assert
        Assert.Equal((ServiceStatus.Error, "Enter an address such as rtsp://192.168.1.123:554/stream1."), (camera.Status, camera.StatusMessage));
        await Assert.ThrowsAsync<InvalidOperationException>(() => OpenAsync(camera));
    }

    [Fact]
    public async Task WhenCameraWasNotAskedYetOrIsStopped_ThenItsIconHasNoColor()
    {
        // Arrange
        await using var server = new TestRtspServer();

        // Act & Assert
        var camera = await StartAsync(server);
        Assert.Equal((ServiceStatus.Running, null), (camera.Status, camera.IconColor));

        // Act & Assert
        await CaptureAsync(camera);
        await camera.StopAsync(CancellationToken.None);
        Assert.Equal((ServiceStatus.Stopped, null), (camera.Status, camera.IconColor));
    }

    [Fact]
    public async Task WhenVideoPlays_ThenItsIconIsGreen()
    {
        // Arrange
        await using var server = new TestRtspServer();
        var camera = await StartAsync(server);

        // Act
        await OpenAsync(camera);

        // Assert
        Assert.Null(camera.LatestImage);
        Assert.Equal("Success", camera.IconColor);
    }

    [Fact]
    public async Task WhenCaptureFails_ThenItsIconIsRedUntilTheNextSuccess()
    {
        // Arrange
        await using var server = new TestRtspServer { Username = "viewer", Password = "secret" };
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry();
        var camera = await StartAsync(server);
        _ = new TestHome(context) { Camera = camera };
        var changes = new List<string?>();
        camera.PropertyChanged += (_, arguments) =>
        {
            if (arguments.PropertyName == nameof(RtspCamera.IconColor))
            {
                changes.Add(camera.IconColor);
            }
        };

        // Act
        await CaptureAsync(camera);
        server.Challenges = [TestRtspServer.BasicChallenge];
        await Assert.ThrowsAsync<CameraException>(() => CaptureAsync(camera));
        server.Challenges = [TestRtspServer.DigestChallenge];
        await CaptureAsync(camera);

        // Assert
        Assert.Equal(["Success", "Error", "Success"], changes);
    }

    [Fact]
    public async Task WhenAddressIsInvalid_ThenItsIconIsRed()
    {
        // Arrange
        await using var server = new TestRtspServer();

        // Act
        var camera = await StartAsync(server, new Uri("http://127.0.0.1/stream2"));

        // Assert
        Assert.Equal((ServiceStatus.Error, "Error"), (camera.Status, camera.IconColor));
    }

    [Fact]
    public async Task WhenVideoIsOpenedInsideATransaction_ThenStateIsNotPartOfIt()
    {
        // Arrange
        await using var server = new TestRtspServer();
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry().WithTransactions();
        var camera = new RtspCamera(NullLogger<RtspCamera>.Instance) { StreamUrl = server.Url.AbsoluteUri };
        _ = new TestHome(context) { Camera = camera };
        await camera.StartAsync(CancellationToken.None);

        // Act
        using (await context.BeginTransactionAsync(TransactionFailureHandling.BestEffort))
        {
            await OpenAsync(camera);
        }

        // Assert
        Assert.True(camera.IsStreaming);
    }

    /// <summary>The packets of a key frame and of the picture after it, which completes it.</summary>
    private static List<byte[]> CreatePictures() => H264Fixture.LoadPictures("ball-high.h264").Take(2)
        .SelectMany((picture, index) => H264Fixture.PackFragmented(picture).Select(payload => TestRtspServer.CreatePacket(payload, (uint)index + 1)))
        .ToList();

    private static async Task<RtspCamera> StartAsync(
        TestRtspServer server,
        Uri? lowResolutionUrl = null,
        VideoResolution imageResolution = VideoResolution.Full,
        TimeProvider? timeProvider = null,
        ILogger<RtspCamera>? logger = null)
    {
        var camera = new RtspCamera(logger ?? NullLogger<RtspCamera>.Instance)
        {
            TimeProvider = timeProvider ?? TimeProvider.System,
            StreamUrl = server.Url.AbsoluteUri,
            LowResolutionStreamUrl = lowResolutionUrl?.AbsoluteUri,
            Username = server.Username,
            Password = server.Password,
            ImageResolution = imageResolution
        };
        await camera.StartAsync(CancellationToken.None);
        return camera;
    }

    private static async Task<TestVideoViewer> OpenAsync(IVideoStreamProvider camera, VideoResolution resolution = VideoResolution.Full) =>
        new(await camera.OpenVideoStreamAsync(new VideoStreamRequest { Resolution = resolution }, CancellationToken.None).WaitAsync(TestTimeouts.Default));

    private static async Task<Image?> CaptureAsync(RtspCamera camera) =>
        await camera.CaptureImageAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

    private static async Task ReadToEndAsync(TestVideoViewer viewer)
    {
        while (await viewer.TryReadAsync() is not null)
        {
            // Frames that were sent before.
        }
    }

    private static Task WaitForClosedConnectionsAsync(TestRtspServer server) => AsyncTestHelpers.WaitUntilAsync(() => server.OpenConnectionCount == 0);
}
