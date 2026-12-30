using HomeBlaze.Abstractions.Common;
using Microsoft.Extensions.Time.Testing;
using Namotion.Devices.RtspCameras;
using Xunit;

namespace HomeBlaze.Cameras.Components.Tests;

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
    public async Task WhenCameraClearsItsLatestImage_ThenThereIsNoCurrentImage()
    {
        // Arrange
        var camera = new TestCamera { Capture = () => Task.FromResult<Image?>(CreateImage(TimeSpan.Zero)) };
        await GetAsync(camera);

        // Act
        camera.LatestImage = null;

        // Assert
        Assert.Null(_refresh.GetCurrent(camera));
        Assert.Null(await GetAsync(camera));
        Assert.Equal(1, camera.CaptureCount);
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
        Assert.Null(_refresh.Error);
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
        Assert.Equal("The camera did not answer.", _refresh.Error);
        Assert.Equal(TimeSpan.FromSeconds(waitInSeconds), _refresh.GetTimeUntilDue(source, interval));

        // Act & Assert
        _time.Advance(TimeSpan.FromSeconds(waitInSeconds - 1));
        await _refresh.GetAsync(source, interval, CancellationToken.None);
        Assert.Equal(2, source.RequestCount);
        Assert.NotNull(_refresh.Error);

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
        Assert.Null(_refresh.Error);
        Assert.Equal(Interval, _refresh.GetTimeUntilDue(source, Interval));
    }

    [Fact]
    public async Task WhenAnotherViewerGetsAnImageAfterAFailure_ThenTheErrorIsGone()
    {
        // Arrange
        var camera = new TestCamera { Capture = () => throw new CameraException("The camera did not answer.") };
        await GetAsync(camera);
        var latest = CreateImage(TimeSpan.Zero);
        camera.LatestImage = latest;

        // Act
        var image = await GetAsync(camera);

        // Assert
        Assert.Same(latest, image);
        Assert.Null(_refresh.Error);
        Assert.Equal(1, camera.CaptureCount);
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
        Assert.Null(_refresh.Error);
    }

    private Task<Image?> GetAsync(IImageProvider source) =>
        _refresh.GetAsync(source, Interval, CancellationToken.None);

    private Image CreateImage(TimeSpan age) => TestImageProvider.CreateImage(_time.GetUtcNow() - age);
}
