using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.Cameras.Abstractions.Video;
using ManagedCodecs.Mjpeg;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Namotion.Devices.RtspCameras.H264;
using Namotion.Devices.RtspCameras.Tests.Testing;
using Namotion.Interceptor;
using Namotion.Interceptor.Hosting;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Transactions;

namespace Namotion.Devices.RtspCameras.Tests;

// Holds the decoder that all tests share, and has to know who waits for it.
[Collection(nameof(NonParallelCollection))]
public class RtspCameraTests
{
    private const string StoppedMessage = "The camera is not running.";

    [Fact]
    public async Task WhenImageIsCaptured_ThenLatestImageIsSetAndConnectionCloses()
    {
        // Arrange
        await using var server = new TestRtspServer { Username = "viewer", Password = "secret" };
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));
        var camera = await StartAsync(server, timeProvider: clock);

        // Act
        var image = await CaptureAsync(camera);

        // Assert
        Assert.NotNull(image);
        Assert.Same(image, camera.LatestImage);
        Assert.Equal("image/jpeg", image.ContentType);
        Assert.Equal(clock.GetUtcNow(), image.CapturedAt);
        Assert.Equal((640, 360), GetSize(image));
        Assert.Equal((ServiceStatus.Running, null), (camera.Status, camera.StatusMessage));
        await WaitForClosedConnectionAsync(server);
    }

    [Fact]
    public async Task WhenCameraIsStartedAndApplied_ThenItDoesNotConnect()
    {
        // Arrange
        await using var server = new TestRtspServer();
        var camera = CreateCamera(server);

        // Act
        await camera.StartAsync(CancellationToken.None);
        await camera.ApplyConfigurationAsync(CancellationToken.None);

        // Assert
        Assert.Equal(ServiceStatus.Running, camera.Status);
        await Assert.ThrowsAsync<TimeoutException>(() => AsyncTestHelpers.WaitUntilAsync(() => server.ConnectionCount > 0, TimeSpan.FromMilliseconds(500)));
    }

    [Fact]
    public async Task WhenCapturesOverlap_ThenTheyShareOneConnectionAndOneImage()
    {
        // Arrange
        var answers = new TaskCompletionSource();
        await using var server = CreateHeldServer(answers);
        var camera = await StartAsync(server);

        // Act
        var captures = Enumerable.Range(0, 10).Select(_ => CaptureAsync(camera)).ToArray();
        answers.SetResult();
        var images = await Task.WhenAll(captures);

        // Assert
        Assert.All(images, image => Assert.Same(camera.LatestImage, image));
        Assert.Equal(1, server.ConnectionCount);
    }

    [Fact]
    public async Task WhenCapturesFollowEachOther_ThenEachTakesANewImage()
    {
        // Arrange
        await using var server = new TestRtspServer();
        var camera = await StartAsync(server);

        // Act
        var first = await CaptureAsync(camera);
        var second = await CaptureAsync(camera);

        // Assert
        Assert.NotSame(first, second);
        Assert.Same(second, camera.LatestImage);
        Assert.Equal(2, server.ConnectionCount);
    }

    [Fact]
    public async Task WhenOneCallerCancels_ThenOtherCallersGetTheImage()
    {
        // Arrange
        var answers = new TaskCompletionSource();
        await using var server = CreateHeldServer(answers);
        var camera = await StartAsync(server);
        using var cancellation = new CancellationTokenSource();
        var canceled = CaptureAsync(camera, cancellation.Token);
        var other = CaptureAsync(camera);

        // Act
        await cancellation.CancelAsync();

        // Assert
        var exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => canceled);
        Assert.Equal(cancellation.Token, exception.CancellationToken);
        Assert.False(other.IsCompleted);
        answers.SetResult();
        Assert.Same(await other, camera.LatestImage);
        Assert.Equal(1, server.ConnectionCount);
    }

    [Fact]
    public async Task WhenOnlyCallerCancels_ThenNextCallerJoinsTheCapture()
    {
        // Arrange
        var answers = new TaskCompletionSource();
        await using var server = CreateHeldServer(answers);
        var camera = await StartAsync(server);
        using var cancellation = new CancellationTokenSource();
        var canceled = CaptureAsync(camera, cancellation.Token);
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => canceled);

        // Act
        var next = CaptureAsync(camera);
        answers.SetResult();

        // Assert
        Assert.Same(await next, camera.LatestImage);
        Assert.Equal(1, server.ConnectionCount);
    }

    [Fact]
    public async Task WhenSizeIsRequested_ThenPictureIsSmallerAndLatestImageStays()
    {
        // Arrange
        await using var server = new TestRtspServer();
        var camera = await StartAsync(server);
        var latestImage = await CaptureAsync(camera);

        // Act
        var image = await GetImageAsync(camera, 320);

        // Assert
        Assert.Equal((320, 180), GetSize(image));
        Assert.Same(latestImage, camera.LatestImage);
    }

    [Fact]
    public async Task WhenOverlappingRequestsHaveDifferentSizes_ThenTheyShareOneConnection()
    {
        // Arrange
        var answers = new TaskCompletionSource();
        await using var server = CreateHeldServer(answers);
        var camera = await StartAsync(server);

        // Act
        var requests = new[] { GetImageAsync(camera, 320), GetImageAsync(camera, 160), GetImageAsync(camera, null) };
        answers.SetResult();
        var images = await Task.WhenAll(requests);

        // Assert
        Assert.Equal([(320, 180), (160, 90), (640, 360)], images.Select(GetSize));
        Assert.Same(images[2], camera.LatestImage);
        Assert.Equal(1, server.ConnectionCount);
    }

    [Theory]
    [InlineData(VideoResolution.Full, true, "/stream1")]
    [InlineData(VideoResolution.Low, true, "/stream2")]
    [InlineData(VideoResolution.Low, false, "/stream1")]
    public async Task WhenImageResolutionIsSet_ThenItsStreamIsUsed(VideoResolution resolution, bool hasLowResolutionUrl, string path)
    {
        // Arrange
        await using var server = new TestRtspServer();
        var camera = await StartAsync(server, camera =>
        {
            camera.ImageResolution = resolution;
            camera.LowResolutionStreamUrl = hasLowResolutionUrl ? server.LowResolutionUrl.AbsoluteUri : null;
        });

        // Act
        await CaptureAsync(camera);

        // Assert
        Assert.Contains($"DESCRIBE rtsp://{server.Url.Authority}{path}", server.ReceivedRequests);
    }

    [Theory]
    [InlineData(null, ServiceStatus.Stopped, "No stream address is configured.")]
    [InlineData(" ", ServiceStatus.Stopped, "No stream address is configured.")]
    [InlineData("rtsp://viewer:secret@127.0.0.1/stream1", ServiceStatus.Error, "Enter the username and password in their own fields, not in the address.")]
    public async Task WhenStreamUrlIsMissingOrInvalid_ThenCaptureThrows(string? streamUrl, ServiceStatus status, string message)
    {
        // Arrange
        var camera = new RtspCamera(NullLogger<RtspCamera>.Instance) { StreamUrl = streamUrl };

        // Act
        await camera.StartAsync(CancellationToken.None);

        // Assert
        Assert.Equal((status, message), (camera.Status, camera.StatusMessage));
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => CaptureAsync(camera));
        Assert.Equal(message, exception.Message);
    }

    [Fact]
    public void WhenStreamUrlIsSet_ThenCaptureIsEnabled()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry();
        var camera = new RtspCamera(NullLogger<RtspCamera>.Instance);
        _ = new TestHome(context) { Camera = camera };
        var isEnabled = camera.TryGetRegisteredSubject()!.Properties.Single(property => property.Name == nameof(RtspCamera.CaptureImage_IsEnabled));
        var before = isEnabled.GetValue();

        // Act
        camera.StreamUrl = "rtsp://127.0.0.1/stream1";

        // Assert
        Assert.Equal((false, true), (before, isEnabled.GetValue()));
    }

    [Fact]
    public async Task WhenCaptureFails_ThenStatusIsUnavailableUntilTheNextSuccess()
    {
        // Arrange
        await using var server = new TestRtspServer { Username = "viewer", Password = "secret" };
        var camera = await StartAsync(server);
        var latestImage = await CaptureAsync(camera);
        server.Challenges = [TestRtspServer.BasicChallenge];

        // Act
        var exception = await Assert.ThrowsAsync<CameraException>(() => CaptureAsync(camera));

        // Assert
        Assert.StartsWith(server.GetMessage("offers only basic"), exception.Message, StringComparison.Ordinal);
        Assert.Equal((ServiceStatus.Unavailable, exception.Message), (camera.Status, camera.StatusMessage));
        Assert.Same(latestImage, camera.LatestImage);

        server.Challenges = [TestRtspServer.DigestChallenge];
        await CaptureAsync(camera);
        Assert.Equal((ServiceStatus.Running, null), (camera.Status, camera.StatusMessage));
    }

    [Fact]
    public async Task WhenListenerOfTheImageFails_ThenNextCaptureTakesANewImage()
    {
        // Arrange
        await using var server = new TestRtspServer();
        var camera = await StartAsync(server);
        var isFailing = true;
        camera.PropertyChanged += (_, args) =>
        {
            if (isFailing && args.PropertyName == nameof(RtspCamera.LatestImage))
            {
                throw new InvalidOperationException("Listener failed.");
            }
        };
        await Assert.ThrowsAsync<InvalidOperationException>(() => CaptureAsync(camera));
        isFailing = false;

        // Act
        var image = await CaptureAsync(camera);

        // Assert
        Assert.NotNull(image);
        Assert.Same(image, camera.LatestImage);
        Assert.Equal(2, server.ConnectionCount);
    }

    [Fact]
    public async Task WhenListenerOfTheImageStopsTheCamera_ThenItStaysStopped()
    {
        // Arrange
        await using var server = new TestRtspServer();
        var camera = await StartAsync(server);
        camera.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(RtspCamera.LatestImage))
            {
                camera.StopAsync(CancellationToken.None);
            }
        };

        // Act
        await Record.ExceptionAsync(() => CaptureAsync(camera)); // Canceled or not, depending on who is first
        await camera.ApplyConfigurationAsync(CancellationToken.None); // Waits for the lock, which the capture may still have

        // Assert
        Assert.NotNull(camera.LatestImage);
        Assert.Equal(ServiceStatus.Stopped, camera.Status);
    }

    [Fact]
    public async Task WhenListenerOfTheImageCancels_ThenCaptureIsNotRepeated()
    {
        // Arrange
        await using var server = new TestRtspServer();
        var camera = await StartAsync(server);
        camera.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(RtspCamera.LatestImage))
            {
                throw new OperationCanceledException();
            }
        };

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CaptureAsync(camera));
        Assert.Equal(1, server.ConnectionCount);
    }

    [Fact]
    public async Task WhenListenerOfTheStatusStopsTheCamera_ThenNoMessageStays()
    {
        // Arrange
        await using var server = new TestRtspServer { Username = "viewer", Password = "secret" };
        var camera = await StartAsync(server, camera => camera.Password = "wrong");
        camera.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(RtspCamera.Status) && camera.Status == ServiceStatus.Unavailable)
            {
                camera.StopAsync(CancellationToken.None);
            }
        };

        // Act
        await Record.ExceptionAsync(() => CaptureAsync(camera));
        await camera.ApplyConfigurationAsync(CancellationToken.None); // Waits for the lock, which the capture may still have

        // Assert
        Assert.Equal((ServiceStatus.Stopped, null), (camera.Status, camera.StatusMessage));
    }

    [Fact]
    public async Task WhenPictureOfAnOlderCaptureIsLate_ThenItKeepsTheStatusOfTheNewerOne()
    {
        // Arrange, with the decoder held between the two pictures of the older capture
        await using var server = new TestRtspServer { Username = "viewer", Password = "secret" };
        var camera = await StartAsync(server);
        Task<Image?> late;
        await KeyFrameDecoder.Gate.WaitAsync();
        try
        {
            var first = GetImageAsync(camera, 320);
            await AsyncTestHelpers.WaitUntilAsync(() => !KeyFrameDecoder.LatestWait.IsCompleted);
            var holdAgain = KeyFrameDecoder.Gate.WaitAsync();
            late = CaptureAsync(camera);
            KeyFrameDecoder.Gate.Release();
            await holdAgain;
            await first;

            server.Challenges = [TestRtspServer.BasicChallenge];
            await Assert.ThrowsAsync<CameraException>(() => CaptureAsync(camera));
        }
        finally
        {
            KeyFrameDecoder.Gate.Release();
        }

        // Act
        var image = await late;

        // Assert
        Assert.NotNull(image);
        Assert.Same(image, camera.LatestImage);
        Assert.Equal(ServiceStatus.Unavailable, camera.Status);
        Assert.StartsWith(server.GetMessage("offers only basic"), camera.StatusMessage, StringComparison.Ordinal);
        Assert.Equal(2, server.ConnectionCount);
    }

    [Theory]
    [InlineData(7, true)]
    [InlineData(8, false)]
    public async Task WhenPictureTakesLongerThan15Seconds_ThenCaptureFails(int secondsPerAnswer, bool isInTime)
    {
        // Arrange
        var clock = new TestClock();
        await using var server = new TestRtspServer
        {
            AnswerInstead = method =>
            {
                // Below the limit of 10 seconds for one answer.
                clock.Advance(TimeSpan.FromSeconds(method is "DESCRIBE" or "SETUP" ? secondsPerAnswer : 0));
                return null;
            }
        };
        var camera = await StartAsync(server, timeProvider: clock);

        // Act
        var exception = await Record.ExceptionAsync(() => CaptureAsync(camera));

        // Assert
        Assert.Equal(isInTime ? null : server.GetMessage("sent no complete picture within 15 seconds."), exception?.Message);
        Assert.Equal(isInTime ? ServiceStatus.Running : ServiceStatus.Unavailable, camera.Status);
    }

    [Fact]
    public async Task WhenCaptureWaitsForDecoder_ThenTheWaitDoesNotCount()
    {
        // Arrange
        var clock = new TestClock();
        await using var server = new TestRtspServer();
        var camera = await StartAsync(server, timeProvider: clock);
        Task<Image?> capture;
        await KeyFrameDecoder.Gate.WaitAsync();
        try
        {
            capture = CaptureAsync(camera);
            await WaitForClosedConnectionAsync(server);

            // Act
            clock.Advance(TimeSpan.FromMinutes(1));
        }
        finally
        {
            KeyFrameDecoder.Gate.Release();
        }

        // Assert
        Assert.NotNull(await capture);
    }

    [Fact]
    public async Task WhenConfigurationChangesDuringCapture_ThenItStartsAgainOnceForAllCallersWithTheNewOne()
    {
        // Arrange
        await using var silentServer = new TestRtspServer { PlayInstead = [] };
        await using var server = new TestRtspServer { Username = "viewer", Password = "secret" };
        var camera = await StartAsync(silentServer);
        var first = CaptureAsync(camera);
        var second = CaptureAsync(camera);
        await WaitForPlayingAsync(silentServer);

        // Act
        Configure(camera, server);
        var applying = camera.ApplyConfigurationAsync(CancellationToken.None);

        // Assert
        Assert.True(applying.IsCompletedSuccessfully);
        var image = await first;
        Assert.NotNull(image);
        Assert.Same(image, await second);
        Assert.Same(image, camera.LatestImage);
        Assert.Equal((ServiceStatus.Running, null), (camera.Status, camera.StatusMessage));
        await WaitForClosedConnectionAsync(silentServer);
        Assert.Equal((1, 1), (silentServer.ConnectionCount, server.ConnectionCount));
        Assert.Empty(silentServer.ReceivedAuthorizations);
    }

    [Fact]
    public async Task WhenConfigurationChangesWhilePictureIsDecoded_ThenAnotherPictureIsTaken()
    {
        // Arrange
        await using var server = new TestRtspServer();
        var camera = await StartAsync(server);
        Task<Image?> capture;
        await KeyFrameDecoder.Gate.WaitAsync();
        try
        {
            capture = CaptureAsync(camera);
            await WaitForClosedConnectionAsync(server);

            // Act
            await camera.ApplyConfigurationAsync(CancellationToken.None);

            // Assert, while the decoder is still held
            await AsyncTestHelpers.WaitUntilAsync(() => server.ConnectionCount == 2);
            Assert.Null(camera.LatestImage);
        }
        finally
        {
            KeyFrameDecoder.Gate.Release();
        }

        var image = await capture;
        Assert.NotNull(image);
        Assert.Same(image, camera.LatestImage);
    }

    [Theory]
    [InlineData(true, "No stream address is configured.")]
    [InlineData(false, StoppedMessage)]
    public async Task WhenCameraLosesItsAddressOrIsStoppedWhilePictureIsDecoded_ThenImageIsNotSet(bool losesAddress, string expected)
    {
        // Arrange
        await using var server = new TestRtspServer();
        var camera = await StartAsync(server);
        await KeyFrameDecoder.Gate.WaitAsync();
        try
        {
            var capture = CaptureAsync(camera);
            await WaitForClosedConnectionAsync(server);

            // Act
            camera.StreamUrl = losesAddress ? null : camera.StreamUrl;
            var change = losesAddress ? camera.ApplyConfigurationAsync(CancellationToken.None) : camera.StopAsync(CancellationToken.None);

            // Assert, while the decoder is still held
            Assert.True(change.IsCompletedSuccessfully);
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => capture);
            Assert.Equal(expected, exception.Message);
        }
        finally
        {
            KeyFrameDecoder.Gate.Release();
        }

        Assert.Null(camera.LatestImage);
        Assert.Equal(ServiceStatus.Stopped, camera.Status);
        Assert.Equal(1, server.ConnectionCount);
    }

    [Fact]
    public async Task WhenCameraIsStoppedAfterPictureIsDecoded_ThenImageIsNotSet()
    {
        // Arrange, with a second size, because the camera can finish the picture only after the write for the first one
        await using var server = new TestRtspServer();
        var camera = await StartAsync(server);
        var callback = new WriteCallback();
        var context = InterceptorSubjectContext.Create();
        context.AddService(callback);
        ((IInterceptorSubject)camera).Context.AddFallbackContext(context);
        await KeyFrameDecoder.Gate.WaitAsync();
        try
        {
            var first = GetImageAsync(camera, 320);
            await AsyncTestHelpers.WaitUntilAsync(() => !KeyFrameDecoder.LatestWait.IsCompleted);
            var wait = KeyFrameDecoder.LatestWait;
            var capture = CaptureAsync(camera);
            await AsyncTestHelpers.WaitUntilAsync(() => KeyFrameDecoder.LatestWait != wait);
            var decoded = KeyFrameDecoder.Gate.WaitAsync();
            callback.RunWithinNextWrite(() =>
            {
                decoded.Wait(TestTimeouts.Default);
                _ = camera.StopAsync(CancellationToken.None);
            });

            // Act
            KeyFrameDecoder.Gate.Release();

            // Assert
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => capture);
            Assert.Equal(StoppedMessage, exception.Message);
            await Record.ExceptionAsync(() => first);
        }
        finally
        {
            KeyFrameDecoder.Gate.Release();
        }

        await Assert.ThrowsAsync<TimeoutException>(() => AsyncTestHelpers.WaitUntilAsync(() => camera.LatestImage is not null, TimeSpan.FromMilliseconds(500)));
    }

    [Fact]
    public async Task WhenAddressWasSetButNotApplied_ThenCaptureUsesTheOldAddressAndLogin()
    {
        // Arrange
        await using var oldServer = new TestRtspServer { Username = "viewer", Password = "secret" };
        await using var newServer = new TestRtspServer { Username = "admin", Password = "other" };
        var camera = await StartAsync(oldServer);

        // Act
        camera.StreamUrl = newServer.Url.AbsoluteUri;
        await CaptureAsync(camera);
        camera.Username = newServer.Username;
        camera.Password = newServer.Password;
        await CaptureAsync(camera);

        // Assert
        Assert.Equal((2, 0), (oldServer.ConnectionCount, newServer.ConnectionCount));
        Assert.All(oldServer.ReceivedAuthorizations, authorization => Assert.Contains("viewer", authorization, StringComparison.Ordinal));

        await camera.ApplyConfigurationAsync(CancellationToken.None);
        await CaptureAsync(camera);
        Assert.Equal((2, 1), (oldServer.ConnectionCount, newServer.ConnectionCount));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenAppliedAddressIsAnotherOne_ThenLatestImageIsCleared(bool isRestarted)
    {
        // Arrange
        await using var server = new TestRtspServer();
        var camera = await StartAsync(server);
        await CaptureAsync(camera);
        camera.StreamUrl = server.LowResolutionUrl.AbsoluteUri;

        // Act
        if (isRestarted)
        {
            await camera.StopAsync(CancellationToken.None);
            await camera.StartAsync(CancellationToken.None);
        }
        else
        {
            await camera.ApplyConfigurationAsync(CancellationToken.None);
        }

        // Assert
        Assert.Null(camera.LatestImage);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenAppliedAddressIsTheSame_ThenLatestImageStays(bool isRestarted)
    {
        // Arrange
        await using var server = new TestRtspServer();
        var camera = await StartAsync(server);
        var image = await CaptureAsync(camera);
        camera.Name = "Driveway";
        camera.Username = "viewer";
        camera.Password = "secret";

        // Act
        if (isRestarted)
        {
            await camera.StopAsync(CancellationToken.None);
            await camera.StartAsync(CancellationToken.None);
        }
        else
        {
            await camera.ApplyConfigurationAsync(CancellationToken.None);
        }

        // Assert
        Assert.NotNull(image);
        Assert.Same(image, camera.LatestImage);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenConfigurationIsAppliedToACameraThatIsNotStarted_ThenItStaysStopped(bool wasStarted)
    {
        // Arrange
        await using var server = new TestRtspServer();
        var camera = CreateCamera(server);
        if (wasStarted)
        {
            await camera.StartAsync(CancellationToken.None);
            await camera.StopAsync(CancellationToken.None);
        }

        // Act
        await camera.ApplyConfigurationAsync(CancellationToken.None);

        // Assert
        Assert.Equal(ServiceStatus.Stopped, camera.Status);
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => CaptureAsync(camera));
        Assert.Equal("The camera is not running.", exception.Message);
        Assert.Equal(0, server.ConnectionCount);
    }

    [Fact]
    public async Task WhenCameraIsRemovedDuringCapture_ThenConnectionCloses()
    {
        // Arrange
        await using var server = new TestRtspServer { PlayInstead = [] };
        var services = new ServiceCollection().AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry().WithHostedServices(services);
        await using var provider = services.BuildServiceProvider();
        var handler = provider.GetRequiredService<IHostedService>();
        await handler.StartAsync(CancellationToken.None);

        var camera = CreateCamera(server);
        var home = new TestHome(context) { Camera = camera };
        await AsyncTestHelpers.WaitUntilAsync(() => camera.Status == ServiceStatus.Running);
        var capture = CaptureAsync(camera);
        await WaitForPlayingAsync(server);

        // Act
        home.Camera = null;

        // Assert
        await WaitForClosedConnectionAsync(server);
        await Assert.ThrowsAsync<InvalidOperationException>(() => capture);
        await AsyncTestHelpers.WaitUntilAsync(() => camera.Status == ServiceStatus.Stopped);
        await handler.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task WhenCaptureIsStartedInsideATransaction_ThenLatestImageIsNotPartOfIt()
    {
        // Arrange
        await using var server = new TestRtspServer();
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry().WithTransactions();
        var camera = CreateCamera(server);
        _ = new TestHome(context) { Camera = camera };
        await camera.StartAsync(CancellationToken.None);

        // Act
        Image? image;
        using (await context.BeginTransactionAsync(TransactionFailureHandling.BestEffort))
        {
            image = await CaptureAsync(camera);
        }

        // Assert
        Assert.NotNull(image);
        Assert.Same(image, camera.LatestImage);
    }

    [Theory]
    [InlineData("p@ss/w:örd")]
    [InlineData("wrong")]
    public async Task WhenLoginIsUsed_ThenNoStateLogOrExceptionContainsIt(string password)
    {
        // Arrange
        await using var server = new TestRtspServer { Path = "/secret-path?token=1", Username = "viewer", Password = "p@ss/w:örd" };
        var logger = new RecordingLogger<RtspCamera>();
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry();
        var camera = CreateCamera(server, logger);
        camera.Password = password;
        _ = new TestHome(context) { Camera = camera };
        await camera.StartAsync(CancellationToken.None);

        // Act
        var exception = await Record.ExceptionAsync(() => CaptureAsync(camera));

        // Assert
        Assert.Equal(password == server.Password, exception is null);
        Assert.Equal(password == server.Password ? 0 : 1, logger.Entries.Count);
        var states = camera.TryGetRegisteredSubject()!.Properties
            .Where(property => property.ReflectionAttributes.OfType<StateAttribute>().Any())
            .Select(property => $"{property.GetValue()}")
            .ToArray();
        Assert.Contains($"{camera.Status}", states);
        var texts = states.Concat(logger.Entries.Select(entry => $"{entry.Message} {entry.Exception}")).Append($"{exception}").ToArray();
        string[] secrets = [password, server.Password, "viewer", "secret-path", "token"];
        Assert.All(secrets, secret => Assert.All(texts, text => Assert.DoesNotContain(secret, text, StringComparison.Ordinal)));
    }

    [Fact]
    public async Task WhenCameraFailsAgainForTheSameReason_ThenItIsLoggedOnce()
    {
        // Arrange
        await using var server = new TestRtspServer { Username = "viewer", Password = "secret" };
        var logger = new RecordingLogger<RtspCamera>();
        var camera = CreateCamera(server, logger);
        camera.Password = "wrong";
        await camera.StartAsync(CancellationToken.None);

        // Act
        await Assert.ThrowsAsync<CameraException>(() => CaptureAsync(camera));
        await Assert.ThrowsAsync<CameraException>(() => CaptureAsync(camera));

        // Assert
        Assert.Equal([server.GetMessage("refused the login.")], logger.Warnings);
    }

    [Fact]
    public async Task WhenImageIsCapturedWithoutACamera_ThenGivenLoginIsUsed()
    {
        // Arrange
        await using var server = new TestRtspServer { Username = "viewer", Password = "secret" };

        // Act
        var image = await CaptureOnceAsync(server, "secret");
        var failure = await Assert.ThrowsAsync<CameraException>(() => CaptureOnceAsync(server, "wrong"));

        // Assert
        Assert.Equal((640, 360), GetSize(image));
        Assert.Equal(server.GetMessage("refused the login."), failure.Message);
        await AsyncTestHelpers.WaitUntilAsync(() => server.OpenConnectionCount == 0);
    }

    [Fact]
    public async Task WhenImageIsCapturedWithAnInvalidAddress_ThenThrows()
    {
        // Act & Assert
        var exception = await Assert.ThrowsAsync<CameraException>(() => RtspCamera.CaptureOnceAsync(
            "http://127.0.0.1/stream1", null, null, RtspAuthentication.Digest, CancellationToken.None));
        Assert.Equal("Enter an address such as rtsp://192.168.1.123:554/stream1.", exception.Message);
    }

    private static Task<Image> CaptureOnceAsync(TestRtspServer server, string password) =>
        RtspCamera.CaptureOnceAsync(server.Url.AbsoluteUri, server.Username, password, RtspAuthentication.Digest, CancellationToken.None)
            .WaitAsync(TestTimeouts.Default);

    /// <summary>A camera that answers only after the source is completed.</summary>
    private static TestRtspServer CreateHeldServer(TaskCompletionSource answers) => new()
    {
        AnswerInstead = _ =>
        {
            answers.Task.Wait(TestTimeouts.Default);
            return null;
        }
    };

    private static RtspCamera CreateCamera(TestRtspServer server, ILogger<RtspCamera>? logger = null, TimeProvider? timeProvider = null)
    {
        var camera = new RtspCamera(logger ?? NullLogger<RtspCamera>.Instance) { TimeProvider = timeProvider ?? TimeProvider.System };
        Configure(camera, server);
        return camera;
    }

    private static void Configure(RtspCamera camera, TestRtspServer server)
    {
        camera.StreamUrl = server.Url.AbsoluteUri;
        camera.Username = server.Username;
        camera.Password = server.Password;
    }

    private static async Task<RtspCamera> StartAsync(TestRtspServer server, Action<RtspCamera>? configure = null, TimeProvider? timeProvider = null)
    {
        var camera = CreateCamera(server, timeProvider: timeProvider);
        configure?.Invoke(camera);
        await camera.StartAsync(CancellationToken.None);
        return camera;
    }

    private static Task<Image?> CaptureAsync(RtspCamera camera, CancellationToken cancellationToken = default) =>
        camera.CaptureImageAsync(cancellationToken).WaitAsync(TestTimeouts.Default, CancellationToken.None);

    private static Task<Image?> GetImageAsync(IImageProvider provider, int? maximumWidth) =>
        provider.GetImageAsync(new ImageRequest { MaximumWidth = maximumWidth }, CancellationToken.None).WaitAsync(TestTimeouts.Default);

    private static Task WaitForPlayingAsync(TestRtspServer server) => AsyncTestHelpers.WaitUntilAsync(
        () => server.ReceivedRequests.Any(request => request.StartsWith("PLAY", StringComparison.Ordinal)));

    /// <summary>Waits until the connection was opened and closed again, so the picture has arrived or the capture has ended.</summary>
    private static Task WaitForClosedConnectionAsync(TestRtspServer server) =>
        AsyncTestHelpers.WaitUntilAsync(() => server is { ConnectionCount: 1, OpenConnectionCount: 0 });

    private static (int Width, int Height) GetSize(Image? image)
    {
        using var picture = new MjpegDecoder().Decode(image!.Data.ToArray());
        return (picture.Width, picture.Height);
    }
}
