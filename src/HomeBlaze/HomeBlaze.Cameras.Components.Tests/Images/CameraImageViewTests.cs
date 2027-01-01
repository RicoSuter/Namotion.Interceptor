using Bunit;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Cameras.Components.Images;
using HomeBlaze.Components.Abstractions.TimeZones;
using HomeBlaze.Components.Tests.Access;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Microsoft.JSInterop;
using Namotion.Devices.RtspCameras;
using Namotion.Interceptor;
using Namotion.Interceptor.Blazor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;
using Xunit;

namespace HomeBlaze.Cameras.Components.Tests.Images;

/// <summary>Calls the view as its script does, which does not run here.</summary>
public class CameraImageViewTests : BunitContext
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 1, 1, 14, 32, 0, TimeSpan.Zero));
    private readonly RecordingLogger<CameraImageView> _logger = new();
    private readonly TestScript _script = new();
    private readonly TestUserPermissions _permissions = new();
    private readonly TestScript _module;
    private readonly TestScript _javaScript;

    public CameraImageViewTests()
    {
        _module = new TestScript { Result = _script };
        _javaScript = new TestScript { Result = _module };
        Services.AddSingleton<IJSRuntime>(_javaScript);
        Services.AddBlazorSubjectTracking(options => options.ThrottleMilliseconds = 0);
        Services.AddSingleton<TimeProvider>(_time);
        Services.AddSingleton<IUserPermissions>(_permissions);
        Services.AddSingleton<ITimeZoneDisplay, TimeZoneDisplayService>();
        Services.AddSingleton<ILogger<CameraImageView>>(_logger);
        SetRendererInfo(new RendererInfo("Server", isInteractive: true));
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
        Assert.Equal(latest.Data.ToArray(), await GetPictureAsync(view, first!.Id));
        Assert.Equal("image/jpeg", first.ContentType);
        Assert.Equal(0, first.Delay);
        Assert.Equal(0, camera.CaptureCount);

        // Act & Assert
        var second = await RefreshAsync(view, first.Id);
        Assert.Equal(captured.Data.ToArray(), await GetPictureAsync(view, second!.Id));
        Assert.Equal("image/png", second.ContentType);
        Assert.NotEqual(first.Id, second.Id);
        Assert.Equal(0, second.Delay);
        Assert.Equal(1, camera.CaptureCount);

        // Act & Assert
        var third = await RefreshAsync(view, second.Id);
        Assert.Equal(second.Id, third!.Id);
        Assert.Equal(15000, third.Delay);
        Assert.Equal(1, camera.CaptureCount);
    }

    [Fact]
    public async Task WhenANewPictureIsSent_ThenItsTimeShowsOnlyOnceTheBrowserShowsIt()
    {
        // Arrange
        var camera = new TestCamera
        {
            LatestImage = TestImageProvider.CreateImage(_time.GetUtcNow() - TimeSpan.FromHours(1)),
            Capture = () => Task.FromResult<Image?>(TestImageProvider.CreateImage(_time.GetUtcNow()))
        };
        var view = RenderView(camera);
        var first = await RefreshAsync(view, 0);

        // Act & Assert
        Assert.Equal(string.Empty, GetStatus(view));
        var second = await RefreshAsync(view, first!.Id);
        Assert.Equal("13:32", GetStatus(view));
        await RefreshAsync(view, second!.Id);
        Assert.Equal("14:32", GetStatus(view));
    }

    [Fact]
    public Task WhenLatestImageChanges_ThenTheScriptRefreshes() =>
        AssertScriptRefreshesAsync(camera => camera.LatestImage = TestImageProvider.CreateImage());

    [Fact]
    public Task WhenStatusChanges_ThenTheScriptRefreshes() =>
        AssertScriptRefreshesAsync(camera => camera.Status = ServiceStatus.Running);

    [Fact]
    public async Task WhenViewIsGone_ThenItsScriptIsStoppedAndReleased()
    {
        // Arrange
        RenderView(new TestCamera());

        // Act
        await DisposeComponentsAsync();

        // Assert
        Assert.Equal(["watchImage"], _module.Calls);
        Assert.Equal(["dispose"], _script.Calls);
        Assert.True(_script.IsReleased);
        Assert.True(_module.IsReleased);
    }

    [Fact]
    public async Task WhenViewIsGoneBeforeItsScriptHasStarted_ThenTheScriptIsStoppedAndReleasedAfterwards()
    {
        // Arrange
        var start = new TaskCompletionSource();
        _module.Running = start.Task;
        RenderView(new TestCamera());
        await DisposeComponentsAsync();
        var callsBefore = _script.Calls.Count;

        // Act
        start.SetResult();

        // Assert
        Assert.Equal(0, callsBefore);
        await AsyncTestHelpers.WaitUntilAsync(() => _script.IsReleased);
        Assert.Equal(["dispose"], _script.Calls);
        Assert.Empty(_logger.Warnings);
    }

    [Fact]
    public async Task WhenPageClosesWhileTheScriptStarts_ThenNothingIsLogged()
    {
        // Arrange
        var start = new TaskCompletionSource();
        _javaScript.Running = start.Task;
        var view = RenderView(new TestCamera());
        await DisposeComponentsAsync();

        // Act
        start.SetCanceled();
        await view.InvokeAsync(() => { });

        // Assert
        Assert.Empty(_logger.Warnings);
    }

    public static TheoryData<Exception> FailuresOfTheStart() =>
        [new JSException("Failed to fetch the module"), new TaskCanceledException("The connection was interrupted")];

    [Theory]
    [MemberData(nameof(FailuresOfTheStart))]
    public void WhenScriptDoesNotStart_ThenAWarningIsLogged(Exception failure)
    {
        // Arrange
        _javaScript.Failure = failure;

        // Act
        RenderView(new TestCamera());

        // Assert
        Assert.Single(_logger.Warnings);
    }

    [Fact]
    public void WhenIntervalIsShorterThanASecond_ThenTheViewThrows()
    {
        // Act & Assert
        Assert.Throws<ArgumentOutOfRangeException>(() => Render<CameraImageView>(parameters => parameters
            .Add(component => component.Source, TestSubjects.Register(new TestCamera()))
            .Add(component => component.Interval, TimeSpan.FromMilliseconds(999))));
    }

    [Fact]
    public void WhenSourceHasATitle_ThenItNamesThePicture()
    {
        // Act
        var view = RenderView(new TestCamera());

        // Assert
        Assert.Equal("Picture of Driveway", view.Find("img").GetAttribute("alt"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void WhenSourceHasNoTitle_ThenTheNameOfItsTypeNamesThePicture(string? title)
    {
        // Act
        var view = RenderView(new TestCamera { Title = title });

        // Assert
        Assert.Equal("Picture of TestCamera", view.Find("img").GetAttribute("alt"));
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
        var renderCount = view.RenderCount;
        await RefreshAsync(view, first.Id);

        // Assert
        Assert.Equal(first.Id, second!.Id);
        Assert.Equal(10000, second.Delay);
        Assert.Equal(renderCount, view.RenderCount);
    }

    [Fact]
    public async Task WhenIntervalIsLong_ThenTheScriptStillAsksOftenEnoughToNoticeANewDay()
    {
        // Arrange
        var camera = new TestCamera { LatestImage = TestImageProvider.CreateImage(_time.GetUtcNow()) };
        var view = Render<CameraImageView>(parameters => parameters
            .Add(component => component.Source, TestSubjects.Register(camera))
            .Add(component => component.Interval, TimeSpan.FromHours(20)));
        var first = await RefreshAsync(view, 0);

        // Act
        var second = await RefreshAsync(view, first!.Id);

        // Assert
        Assert.Equal(TimeSpan.FromMinutes(5), TimeSpan.FromMilliseconds(second!.Delay));
        Assert.Equal(0, camera.CaptureCount);
    }

    [Fact]
    public async Task WhenPictureIsSent_ThenItsArrayIsUsedUnlessItHoldsMore()
    {
        // Arrange
        byte[] bytes = [1, 2, 3, 4];
        var camera = new TestCamera { LatestImage = new Image { Data = bytes, ContentType = "image/jpeg" } };
        var view = RenderView(camera);

        // Act
        var update = await RefreshAsync(view, 0);
        var whole = await GetPictureAsync(view, update!.Id);
        camera.LatestImage = new Image { Data = bytes.AsMemory(1, 2), ContentType = "image/jpeg" };
        update = await RefreshAsync(view, 0);
        var part = await GetPictureAsync(view, update!.Id);

        // Assert
        Assert.Same(bytes, whole);
        Assert.Equal([2, 3], part);
    }

    [Fact]
    public async Task WhenPictureIsNotTheCurrentOneAnymore_ThenItIsNotSent()
    {
        // Arrange
        var camera = new TestCamera { LatestImage = TestImageProvider.CreateImage(_time.GetUtcNow()) };
        var view = RenderView(camera);
        var first = await RefreshAsync(view, 0);

        // Act & Assert
        camera.LatestImage = TestImageProvider.CreateImage(_time.GetUtcNow());
        Assert.Null(await GetPictureAsync(view, first!.Id));

        // Act & Assert
        camera.LatestImage = null;
        Assert.Null(await GetPictureAsync(view, 0));
    }

    // Blazor numbers the byte arrays of a circuit without a lock and serializes the result of an asynchronous method outside
    // the dispatcher, so the pictures of two tiles could be swapped. That is too rare to show in a test of the tiles.
    [Fact]
    public void WhenScriptGetsBytes_ThenTheMethodIsSynchronous()
    {
        // Act
        var methods = typeof(CameraImageView).GetMethods().Where(method => method.IsDefined(typeof(JSInvokableAttribute), false)).ToList();

        // Assert
        Assert.Equal(typeof(byte[]), Assert.Single(methods, method => method.Name == nameof(CameraImageView.GetPicture)).ReturnType);
        Assert.DoesNotContain(typeof(CameraImageUpdate).GetProperties(), property => property.PropertyType == typeof(byte[]));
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
        Assert.NotEqual(0, second!.Id);
        Assert.NotNull(await GetPictureAsync(view, second.Id));
    }

    [Fact]
    public async Task WhenCameraClearsItsPicture_ThenTheBrowserIsToldToShowNone()
    {
        // Arrange
        var camera = new TestCamera { LatestImage = TestImageProvider.CreateImage(_time.GetUtcNow()) };
        var view = RenderView(camera);
        var first = await RefreshAsync(view, 0);
        await RefreshAsync(view, first!.Id);
        camera.LatestImage = null;

        // Act
        var second = await RefreshAsync(view, first.Id);

        // Assert
        Assert.Equal(0, second!.Id);
        await RefreshAsync(view, second.Id);
        Assert.Equal(string.Empty, GetStatus(view));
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
    public async Task WhenOnlyTheLatestPictureIsWanted_ThenItShowsWithoutANewOneAlsoWhenThereIsNone()
    {
        // Arrange
        var camera = new TestCamera();
        var view = Render<CameraImageView>(parameters => parameters
            .Add(component => component.Source, TestSubjects.Register(camera))
            .Add(component => component.ShowsOnlyLatest, true)
            .Add(component => component.ChildContent, status => $"<span class=\"status\">{status.CapturedAt:HH:mm}</span>"));

        // Act & Assert
        Assert.Null(await RefreshAsync(view, 0));

        // Act
        camera.LatestImage = TestImageProvider.CreateImage(_time.GetUtcNow() - TimeSpan.FromHours(1));
        var first = await RefreshAsync(view, 0);
        var picture = await GetPictureAsync(view, first!.Id);
        var second = await RefreshAsync(view, first.Id);

        // Assert
        Assert.NotNull(picture);
        Assert.Null(second);
        Assert.Equal("13:32", GetStatus(view));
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
        Assert.Equal("13:32 The camera did not answer.", GetStatus(view));
    }

    [Theory]
    [InlineData(ImageFit.Crop, "cover")]
    [InlineData(ImageFit.Whole, "contain")]
    [InlineData(ImageFit.Stretch, "fill")]
    public void WhenFitIsSet_ThenThePictureFillsTheViewThatWay(ImageFit fit, string expected)
    {
        // Act
        var view = Render<CameraImageView>(parameters => parameters
            .Add(component => component.Source, TestSubjects.Register(new TestCamera()))
            .Add(component => component.Fit, fit));

        // Assert
        Assert.Contains($"object-fit: {expected}", view.Find("img").GetAttribute("style"));
    }

    private async Task AssertScriptRefreshesAsync(Action<TestCamera> change)
    {
        // Arrange
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry().WithReadPropertyRecorder();
        var camera = new TestCamera(context);
        RenderView(camera);
        var callsBefore = _script.Calls.Count;

        // Act
        change(camera);

        // Assert
        Assert.Equal(0, callsBefore);
        await AsyncTestHelpers.WaitUntilAsync(() => _script.Calls.Contains("refresh"));
    }

    private IRenderedComponent<CameraImageView> RenderView(IImageProvider source, bool isPaused = false) =>
        Render<CameraImageView>(parameters => parameters
            .Add(component => component.Source, TestSubjects.Register(source))
            .Add(component => component.IsPaused, isPaused)
            .Add(component => component.ChildContent, status => $"<span class=\"status\">{$"{status.CapturedAt:HH:mm} {status.Error}".Trim()}</span>"));

    private static string GetStatus(IRenderedComponent<CameraImageView> view) => view.Find(".status").TextContent;

    private static Task<CameraImageUpdate?> RefreshAsync(IRenderedComponent<CameraImageView> view, int shownId) =>
        view.InvokeAsync(() => view.Instance.RefreshAsync(shownId));

    private static Task<byte[]?> GetPictureAsync(IRenderedComponent<CameraImageView> view, int id) =>
        view.InvokeAsync(() => view.Instance.GetPicture(id));
}
