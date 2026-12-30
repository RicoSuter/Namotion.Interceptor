using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.Cameras.Components.Images;
using Microsoft.Extensions.Time.Testing;
using Namotion.Devices.RtspCameras;
using Xunit;

namespace HomeBlaze.Cameras.Components.Tests.Images;

public class ImageRefreshTests
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(15);

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 1, 1, 14, 32, 0, TimeSpan.Zero));
    private readonly ImageRefresh _refresh;

    public ImageRefreshTests()
    {
        _refresh = new ImageRefresh(_time);
    }

    [Fact]
    public async Task WhenLatestImageIsFresh_ThenItIsUsedWithoutACapture()
    {
        // Arrange
        var latest = CreateImage(TimeSpan.FromSeconds(14));
        var camera = new TestCamera { LatestImage = latest };

        // Act
        var image = await GetAsync(camera);

        // Assert
        Assert.Same(latest, image);
        Assert.Equal(0, camera.CaptureCount);
        Assert.Equal(TimeSpan.FromSeconds(1), _refresh.GetTimeUntilDue(camera, Interval));
    }

    [Fact]
    public async Task WhenLatestImageIsOld_ThenANewOneIsCaptured()
    {
        // Arrange
        var captured = CreateImage(TimeSpan.Zero);
        var camera = new TestCamera { LatestImage = CreateImage(Interval), Capture = () => Task.FromResult<Image?>(captured) };
        var dueBefore = _refresh.GetTimeUntilDue(camera, Interval);

        // Act
        var image = await GetAsync(camera);

        // Assert
        Assert.Equal(TimeSpan.Zero, dueBefore);
        Assert.Same(captured, image);
        Assert.Equal(1, camera.CaptureCount);
        Assert.Equal(Interval, _refresh.GetTimeUntilDue(camera, Interval));
    }

    [Fact]
    public async Task WhenLatestImageHasATimeInTheFuture_ThenItDoesNotCountAsFresh()
    {
        // Arrange
        var camera = new TestCamera { LatestImage = CreateImage(TimeSpan.FromHours(-1)) };

        // Act
        await GetAsync(camera);

        // Assert
        Assert.Equal(1, camera.CaptureCount);
        Assert.Equal(Interval, _refresh.GetTimeUntilDue(camera, Interval));
    }

    [Fact]
    public async Task WhenSeveralViewersShareACamera_ThenItCapturesOnceForAll()
    {
        // Arrange
        var camera = new TestCamera { Capture = () => Task.FromResult<Image?>(CreateImage(TimeSpan.Zero)) };
        await GetAsync(camera);

        // Act
        for (var viewer = 0; viewer < 9; viewer++)
        {
            await new ImageRefresh(_time).GetAsync(camera, Interval, CancellationToken.None);
        }

        // Assert
        Assert.Equal(1, camera.CaptureCount);
    }

    [Fact]
    public async Task WhenCameraClearsItsLatestImage_ThenANewOneIsCapturedAtOnceButOnlyOnce()
    {
        // Arrange
        var camera = new TestCamera { Capture = () => Task.FromResult<Image?>(CreateImage(TimeSpan.Zero)) };
        await GetAsync(camera);

        camera.Capture = () => Task.FromResult<Image?>(null);

        // Act
        camera.LatestImage = null;

        // Assert
        Assert.Null(_refresh.GetCurrent(camera));
        Assert.Equal(TimeSpan.Zero, _refresh.GetTimeUntilDue(camera, Interval));

        // Act & Assert: the camera has no picture now, which is no reason to ask it without a pause.
        await GetAsync(camera);
        await GetAsync(camera);
        Assert.Equal(2, camera.CaptureCount);
        Assert.Equal(Interval, _refresh.GetTimeUntilDue(camera, Interval));
    }

    [Fact]
    public async Task WhenCameraClearsAnImageThatCameAfterTheRequest_ThenANewOneIsCapturedAtOnce()
    {
        // Arrange
        var camera = new TestCamera { Capture = () => Task.FromResult<Image?>(null) };
        await GetAsync(camera);
        camera.LatestImage = CreateImage(TimeSpan.Zero);
        var dueBefore = _refresh.GetTimeUntilDue(camera, Interval);

        // Act
        camera.LatestImage = null;

        // Assert
        Assert.Equal(Interval, dueBefore);
        Assert.Equal(TimeSpan.Zero, _refresh.GetTimeUntilDue(camera, Interval));
    }

    [Fact]
    public async Task WhenCameraDoesNotReportItsImageAsTheLatestOne_ThenTheCapturedOneIsUsedUntilItReportsOne()
    {
        // Arrange
        var captured = CreateImage(TimeSpan.Zero);
        var latest = CreateImage(TimeSpan.Zero);
        var camera = new TestCamera { IsLatestImageSet = false, Capture = () => Task.FromResult<Image?>(captured) };

        // Act & Assert
        Assert.Same(captured, await GetAsync(camera));
        Assert.Same(captured, await GetAsync(camera));
        Assert.Equal(1, camera.CaptureCount);

        // Act & Assert
        camera.LatestImage = latest;
        Assert.Same(latest, await GetAsync(camera));
    }

    [Fact]
    public async Task WhenSourceHasNoState_ThenTheLastImageIsKeptAndAskedForInFullSize()
    {
        // Arrange
        var captured = CreateImage(TimeSpan.Zero);
        var source = new TestImageProvider { Answer = _ => Task.FromResult<Image?>(captured) };
        await GetAsync(source);
        _time.Advance(TimeSpan.FromSeconds(14));

        // Act
        var image = await GetAsync(source);

        // Assert
        Assert.Same(captured, image);
        Assert.Same(captured, _refresh.GetCurrent(source));
        Assert.Equal(1, source.RequestCount);
        Assert.Equal(new ImageRequest(), source.LastRequest);
    }

    [Fact]
    public async Task WhenSourceHasNoPictureRightNow_ThenTheLastImageStaysWithoutAnError()
    {
        // Arrange
        var captured = CreateImage(TimeSpan.Zero);
        var source = new TestImageProvider { Answer = _ => Task.FromResult<Image?>(captured) };
        await GetAsync(source);
        source.Answer = _ => Task.FromResult<Image?>(null);
        _time.Advance(Interval);

        // Act
        var image = await GetAsync(source);

        // Assert
        Assert.Same(captured, image);
        Assert.Equal(2, source.RequestCount);
        Assert.Null(ImageRefresh.GetError(source));
    }

    [Theory]
    [InlineData(3600)]
    [InlineData(null)]
    public async Task WhenSourceReturnsAnOldImageOrOneWithoutTime_ThenTheNextRequestWaitsForTheInterval(int? ageInSeconds)
    {
        // Arrange
        var image = ageInSeconds is { } age ? CreateImage(TimeSpan.FromSeconds(age)) : TestImageProvider.CreateImage();
        var source = new TestImageProvider { Answer = _ => Task.FromResult<Image?>(image) };
        await GetAsync(source);
        _time.Advance(TimeSpan.FromSeconds(14));

        // Act & Assert
        Assert.Same(image, await GetAsync(source));
        Assert.Equal(1, source.RequestCount);

        // Act & Assert
        _time.Advance(TimeSpan.FromSeconds(1));
        await GetAsync(source);
        Assert.Equal(2, source.RequestCount);
    }

    [Theory]
    [InlineData(15, 60)]
    [InlineData(300, 300)]
    public async Task WhenRequestFails_ThenTheLastImageStaysAndTheNextRequestWaitsLonger(int intervalInSeconds, int waitInSeconds)
    {
        // Arrange
        var interval = TimeSpan.FromSeconds(intervalInSeconds);
        var captured = CreateImage(TimeSpan.Zero);
        var source = new TestImageProvider { Answer = _ => Task.FromResult<Image?>(captured) };
        await _refresh.GetAsync(source, interval, CancellationToken.None);
        source.Answer = _ => throw new CameraException("The camera did not answer.");
        _time.Advance(interval);

        // Act
        var image = await _refresh.GetAsync(source, interval, CancellationToken.None);

        // Assert
        Assert.Same(captured, image);
        Assert.Equal("The camera did not answer.", ImageRefresh.GetError(source));
        Assert.Equal(TimeSpan.FromSeconds(waitInSeconds), _refresh.GetTimeUntilDue(source, interval));

        // Act & Assert
        _time.Advance(TimeSpan.FromSeconds(waitInSeconds - 1));
        await _refresh.GetAsync(source, interval, CancellationToken.None);
        Assert.Equal(2, source.RequestCount);
        Assert.NotNull(ImageRefresh.GetError(source));

        // Act & Assert
        _time.Advance(TimeSpan.FromSeconds(1));
        await _refresh.GetAsync(source, interval, CancellationToken.None);
        Assert.Equal(3, source.RequestCount);
    }

    [Fact]
    public async Task WhenRequestSucceedsAfterAFailure_ThenTheErrorIsGoneAndTheIntervalAppliesAgain()
    {
        // Arrange
        var source = new TestImageProvider { Answer = _ => throw new CameraException("The camera did not answer.") };
        await GetAsync(source);
        source.Answer = _ => Task.FromResult<Image?>(CreateImage(TimeSpan.Zero));
        _time.Advance(TimeSpan.FromSeconds(60));

        // Act
        await GetAsync(source);

        // Assert
        Assert.Null(ImageRefresh.GetError(source));
        Assert.Equal(Interval, _refresh.GetTimeUntilDue(source, Interval));
    }

    [Theory]
    [InlineData(15, 60)]
    [InlineData(300, 300)]
    public async Task WhenRequestOfAnotherViewerFailed_ThenTheErrorIsSharedAndNoRequestStartsWithinTheWait(int intervalInSeconds, int waitInSeconds)
    {
        // Arrange
        var interval = TimeSpan.FromSeconds(intervalInSeconds);
        var source = new TestImageProvider { Answer = _ => throw new CameraException("The camera refused the login.") };
        await GetAsync(source);
        var second = new ImageRefresh(_time);

        // Act
        await second.GetAsync(source, interval, CancellationToken.None);

        // Assert
        Assert.Equal(1, source.RequestCount);
        Assert.Equal("The camera refused the login.", ImageRefresh.GetError(source));
        Assert.Equal(TimeSpan.FromSeconds(waitInSeconds), second.GetTimeUntilDue(source, interval));

        // Act & Assert
        _time.Advance(TimeSpan.FromSeconds(waitInSeconds));
        await second.GetAsync(source, interval, CancellationToken.None);
        Assert.Equal(2, source.RequestCount);
    }

    [Fact]
    public async Task WhenAnotherViewerSucceedsAfterAFailure_ThenTheErrorIsGoneForAllViewers()
    {
        // Arrange
        var source = new TestImageProvider { Answer = _ => throw new CameraException("The camera did not answer.") };
        await _refresh.GetAsync(source, TimeSpan.FromHours(1), CancellationToken.None);
        source.Answer = _ => Task.FromResult<Image?>(CreateImage(TimeSpan.Zero));
        _time.Advance(TimeSpan.FromSeconds(60));

        // Act
        await new ImageRefresh(_time).GetAsync(source, Interval, CancellationToken.None);

        // Assert
        Assert.Null(ImageRefresh.GetError(source));
        Assert.Equal(TimeSpan.Zero, _refresh.GetTimeUntilDue(source, Interval));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhenCameraGetsAnImageElsewhereAfterAFailure_ThenTheWaitIsOver(bool hadImage)
    {
        // Arrange
        var camera = new TestCamera
        {
            LatestImage = hadImage ? CreateImage(TimeSpan.FromHours(1)) : null,
            Capture = () => throw new CameraException("The camera did not answer.")
        };
        await GetAsync(camera);
        var errorBefore = ImageRefresh.GetError(camera);

        // Act
        var latest = CreateImage(TimeSpan.Zero);
        camera.LatestImage = latest;

        // Assert
        Assert.NotNull(errorBefore);
        Assert.Null(ImageRefresh.GetError(camera));
        Assert.Same(latest, await GetAsync(camera));
        Assert.Equal(1, camera.CaptureCount);
        Assert.Equal(Interval, _refresh.GetTimeUntilDue(camera, Interval));

        // Act & Assert
        camera.LatestImage = null;
        Assert.Null(ImageRefresh.GetError(camera));
    }

    [Fact]
    public async Task WhenStatusChangesAfterAFailure_ThenTheWaitIsOverForAllViewers()
    {
        // Arrange
        var camera = CreateFailingCamera();
        await GetAsync(camera);
        var errorBefore = ImageRefresh.GetError(camera);

        // Act
        camera.Status = ServiceStatus.Running;

        // Assert
        Assert.NotNull(errorBefore);
        Assert.Null(ImageRefresh.GetError(camera));
        Assert.Equal(TimeSpan.Zero, _refresh.GetTimeUntilDue(camera, Interval));
        Assert.Equal(TimeSpan.Zero, new ImageRefresh(_time).GetTimeUntilDue(camera, Interval));
    }

    [Fact]
    public async Task WhenRequestFailsAgainAfterAStatusChange_ThenTheNextRequestWaitsAgain()
    {
        // Arrange
        var camera = CreateFailingCamera();
        await GetAsync(camera);
        camera.Status = ServiceStatus.Running;

        // Act
        await GetAsync(camera);
        await GetAsync(camera);

        // Assert
        Assert.Equal(2, camera.CaptureCount);
        Assert.NotNull(ImageRefresh.GetError(camera));
        Assert.Equal(TimeSpan.FromSeconds(60), _refresh.GetTimeUntilDue(camera, Interval));
    }

    [Fact]
    public async Task WhenRequestFailsWhileTheViewerLeaves_ThenItCountsAsCanceled()
    {
        // Arrange
        using var leaving = new CancellationTokenSource();
        var answer = new TaskCompletionSource<Image?>();
        var source = new TestImageProvider { Answer = _ => answer.Task };
        var running = _refresh.GetAsync(source, Interval, leaving.Token);
        await leaving.CancelAsync();

        // Act
        answer.SetException(new CameraException("The connection was closed."));

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
        Assert.Null(ImageRefresh.GetError(source));
    }

    [Fact]
    public async Task WhenARequestIsStillRunning_ThenNoSecondOneStarts()
    {
        // Arrange
        var answer = new TaskCompletionSource<Image?>();
        var source = new TestImageProvider { Answer = _ => answer.Task };
        var running = GetAsync(source);
        _time.Advance(TimeSpan.FromHours(1));

        // Act
        var second = GetAsync(source);

        // Assert
        Assert.True(second.IsCompleted);
        Assert.Null(await second);
        Assert.Equal(1, source.RequestCount);
        Assert.Equal(Interval, _refresh.GetTimeUntilDue(source, Interval));
        var captured = CreateImage(TimeSpan.Zero);
        answer.SetResult(captured);
        Assert.Same(captured, await running);
    }

    [Fact]
    public async Task WhenViewerLeaves_ThenTheRequestIsCanceledWithoutAnError()
    {
        // Arrange
        using var leaving = new CancellationTokenSource();
        var source = new TestImageProvider
        {
            Answer = async token =>
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                return null;
            }
        };
        var running = _refresh.GetAsync(source, Interval, leaving.Token);

        // Act
        await leaving.CancelAsync();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
        Assert.Null(ImageRefresh.GetError(source));
    }

    private Task<Image?> GetAsync(IImageProvider source) =>
        _refresh.GetAsync(source, Interval, CancellationToken.None);

    // Fails as a camera does: its status changes before the request ends.
    private static TestCamera CreateFailingCamera()
    {
        var camera = new TestCamera { Status = ServiceStatus.Running };
        camera.Capture = () =>
        {
            camera.Status = ServiceStatus.Unavailable;
            throw new CameraException("The camera refused the login.");
        };
        return camera;
    }

    private Image CreateImage(TimeSpan age) => TestImageProvider.CreateImage(_time.GetUtcNow() - age);
}
