using Bunit;
using HomeBlaze.Abstractions.Common;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Namotion.Devices.RtspCameras;
using Xunit;

namespace HomeBlaze.Cameras.Components.Tests;

/// <summary>Calls the view as its script does, which does not run here.</summary>
public class CameraImageViewTests : BunitContext
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 1, 1, 14, 32, 0, TimeSpan.Zero));

    public CameraImageViewTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<TimeProvider>(_time);
    }

    [Fact]
    public async Task WhenBrowserShowsNothing_ThenTheOldPictureComesFirstAndIsThenReplacedByANewOne()
    {
        // Arrange
        var latest = TestImageProvider.CreateImage(_time.GetUtcNow() - TimeSpan.FromHours(1));
        var captured = new Image { Data = new byte[] { 4, 5 }, ContentType = "image/png", CapturedAt = _time.GetUtcNow() };
        var camera = new TestCamera { LatestImage = latest, Capture = () => Task.FromResult<Image?>(captured) };
        var view = RenderView(camera);

        // Act & Assert
        var first = await RefreshAsync(view, 0);
        Assert.Equal(latest.Data.ToArray(), await ReadAsync(first));
        Assert.Equal("image/jpeg", first!.ContentType);
        Assert.Equal(0, first.Delay);
        Assert.Equal(0, camera.CaptureCount);

        // Act & Assert
        var second = await RefreshAsync(view, first.Id);
        Assert.Equal(captured.Data.ToArray(), await ReadAsync(second));
        Assert.Equal("image/png", second!.ContentType);
        Assert.NotEqual(first.Id, second.Id);
        Assert.Equal(15000, second.Delay);
        Assert.Equal(1, camera.CaptureCount);
    }

    [Fact]
    public async Task WhenBrowserShowsTheCurrentPicture_ThenItIsNotSentAgain()
    {
        // Arrange
        var camera = new TestCamera { LatestImage = TestImageProvider.CreateImage(_time.GetUtcNow()) };
        var view = RenderView(camera);
        var first = await RefreshAsync(view, 0);
        _time.Advance(TimeSpan.FromSeconds(5));

        // Act
        var second = await RefreshAsync(view, first!.Id);

        // Assert
        Assert.Equal(first.Id, second!.Id);
        Assert.Null(second.Data);
        Assert.Equal(10000, second.Delay);
    }

    [Fact]
    public async Task WhenTheAnswerWasLost_ThenThePictureIsSentAgain()
    {
        // Arrange
        var camera = new TestCamera { LatestImage = TestImageProvider.CreateImage(_time.GetUtcNow()) };
        var view = RenderView(camera);
        await RefreshAsync(view, 0);

        // Act
        var second = await RefreshAsync(view, 0);

        // Assert
        Assert.NotNull(second!.Data);
    }

    [Fact]
    public async Task WhenCameraClearsItsPicture_ThenTheBrowserIsToldToShowNone()
    {
        // Arrange
        var camera = new TestCamera { LatestImage = TestImageProvider.CreateImage(_time.GetUtcNow()) };
        var view = RenderView(camera);
        var first = await RefreshAsync(view, 0);
        camera.LatestImage = null;

        // Act
        var second = await RefreshAsync(view, first!.Id);

        // Assert
        Assert.Equal(0, second!.Id);
        Assert.Null(second.Data);
        Assert.Equal(string.Empty, view.Find(".status").TextContent);
    }

    [Fact]
    public async Task WhenPictureArrivesAfterTheViewIsGone_ThenItIsDropped()
    {
        // Arrange
        var answer = new TaskCompletionSource<Image?>();
        var leaving = CancellationToken.None;
        var source = new TestImageProvider
        {
            Answer = token =>
            {
                leaving = token;
                return answer.Task;
            }
        };
        var view = RenderView(source);
        var refresh = view.InvokeAsync(() => view.Instance.RefreshAsync(0));

        // Act
        await DisposeComponentsAsync();
        answer.SetResult(TestImageProvider.CreateImage());

        // Assert
        Assert.Null(await refresh);
        Assert.True(leaving.IsCancellationRequested);
    }

    [Fact]
    public async Task WhenViewIsPaused_ThenItAsksForNoPicture()
    {
        // Arrange
        var camera = new TestCamera();
        var view = RenderView(camera, isPaused: true);

        // Act
        var update = await RefreshAsync(view, 0);

        // Assert
        Assert.Null(update);
        Assert.Equal(0, camera.CaptureCount);
    }

    [Fact]
    public async Task WhenRequestFails_ThenThePictureStaysAndItsTimeAndTheErrorShow()
    {
        // Arrange
        var camera = new TestCamera
        {
            LatestImage = TestImageProvider.CreateImage(_time.GetUtcNow() - TimeSpan.FromHours(1)),
            Capture = () => throw new CameraException("The camera did not answer.")
        };
        var view = RenderView(camera);
        var first = await RefreshAsync(view, 0);

        // Act
        var second = await RefreshAsync(view, first!.Id);

        // Assert
        Assert.Equal(first.Id, second!.Id);
        Assert.Equal(60000, second.Delay);
        Assert.Equal("13:32 The camera did not answer.", view.Find(".status").TextContent);
    }

    [Theory]
    [InlineData(ImageFit.Crop, "cover")]
    [InlineData(ImageFit.Whole, "contain")]
    [InlineData(ImageFit.Stretch, "fill")]
    public void WhenFitIsSet_ThenThePictureFillsTheViewThatWay(ImageFit fit, string expected)
    {
        // Act
        var view = Render<CameraImageView>(parameters => parameters
            .Add(component => component.Source, new TestCamera())
            .Add(component => component.Fit, fit));

        // Assert
        Assert.Contains($"object-fit: {expected}", view.Find("img").GetAttribute("style"));
    }

    private IRenderedComponent<CameraImageView> RenderView(IImageProvider source, bool isPaused = false) =>
        Render<CameraImageView>(parameters => parameters
            .Add(component => component.Source, source)
            .Add(component => component.IsPaused, isPaused)
            .Add(component => component.ChildContent, status => $"<span class=\"status\">{$"{status.CapturedAt:HH:mm} {status.Error}".Trim()}</span>"));

    private static Task<CameraImageUpdate?> RefreshAsync(IRenderedComponent<CameraImageView> view, int shownId) =>
        view.InvokeAsync(() => view.Instance.RefreshAsync(shownId));

    private static async Task<byte[]> ReadAsync(CameraImageUpdate? update)
    {
        Assert.NotNull(update?.Data);
        using var content = new MemoryStream();
        await update.Data.Stream.CopyToAsync(content);
        return content.ToArray();
    }
}
