using Bunit;
using HomeBlaze.Cameras.Abstractions.Video;
using HomeBlaze.Cameras.Components.Images;
using HomeBlaze.Cameras.Components.LiveVideo;
using HomeBlaze.Components.Abstractions.TimeZones;
using HomeBlaze.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Parent;
using Xunit;

namespace HomeBlaze.Cameras.Components.Tests.LiveVideo;

/// <summary>Calls the view as its script does, which does not run here.</summary>
public class CameraVideoViewTests : BunitContext
{
    private readonly TestScript _script = new();
    private readonly TestScript _module;
    private readonly TestHome _home;
    private readonly TestLiveCamera _camera = new();
    private CameraVideoStatus? _video;

    public CameraVideoViewTests()
    {
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry().WithParents().WithLifecycle();
        _home = new TestHome(context) { Video = _camera };
        _module = new TestScript { Result = _script };
        Services.AddLogging();
        Services.AddSingleton<IJSRuntime>(new TestScript { Result = _module });
        Services.AddSingleton(TimeProvider.System);
        Services.AddSingleton<ITimeZoneDisplay, TimeZoneDisplayService>();
        Services.AddSingleton(new SubjectPathResolver(context, () => _home));
        SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    [Theory]
    [InlineData(VideoResolution.Full, "camera-streams/Video?resolution=full")]
    [InlineData(VideoResolution.Low, "camera-streams/Video?resolution=low")]
    public async Task WhenVideoIsReported_ThenItsAddressIsRelativeToThePageAndNamesTheResolution(VideoResolution resolution, string expected)
    {
        // Arrange
        var view = RenderView(resolution);

        // Act & Assert
        Assert.Equal(expected, await ReportAsync(view, CameraVideoState.Live));
    }

    [Fact]
    public async Task WhenPathHasSpecialCharacters_ThenItsSegmentsAreEscaped()
    {
        // Arrange
        _home.Video = null;
        _home.Rooms = new() { ["Front yard #1?ä"] = _camera };
        var view = RenderView();

        // Act & Assert
        Assert.Equal("camera-streams/Rooms/Front%20yard%20%231%3F%C3%A4?resolution=full", await ReportAsync(view, CameraVideoState.Connecting));
    }

    [Fact]
    public async Task WhenSubjectMoves_ThenTheNextReportReturnsItsNewAddress()
    {
        // Arrange
        var view = RenderView();

        // Act
        _home.Rooms = new() { ["Garage"] = _camera };
        _home.Video = null;

        // Assert
        Assert.Equal("camera-streams/Rooms/Garage?resolution=full", await ReportAsync(view, CameraVideoState.Error));
        Assert.Equal(CameraVideoState.Error, _video!.State);
    }

    [Fact]
    public async Task WhenSubjectIsRemoved_ThenTheReportReturnsNoAddressAndTheViewSaysSo()
    {
        // Arrange
        var view = RenderView();

        // Act
        _home.Video = null;

        // Assert
        Assert.Null(await ReportAsync(view, CameraVideoState.Connecting));
        Assert.Equal(new CameraVideoStatus(CameraVideoState.Gone), _video);
    }

    [Fact]
    public void WhenSubjectIsNotPartOfTheHome_ThenNoVideoIsTried()
    {
        // Arrange
        _home.Video = null;

        // Act
        RenderView();

        // Assert
        Assert.Equal(new CameraVideoStatus(CameraVideoState.Gone), _video);
        Assert.DoesNotContain("playVideo", _module.Calls);
    }

    [Theory]
    [InlineData(null, "The connection for live video failed.")]
    [InlineData("", "The connection for live video failed.")]
    [InlineData("192.168.1.123:554 did not answer.", "192.168.1.123:554 did not answer.")]
    public async Task WhenVideoFails_ThenTheErrorIsTheReason(string? reason, string expected)
    {
        // Arrange
        var view = RenderView();

        // Act
        await ReportAsync(view, CameraVideoState.Error, reason);

        // Assert
        Assert.Equal(new CameraVideoStatus(CameraVideoState.Error, expected), _video);
    }

    [Theory]
    [InlineData(CameraVideoState.Connecting, false, true)]
    [InlineData(CameraVideoState.Live, true, true)]
    [InlineData(CameraVideoState.Error, false, true)]
    [InlineData(CameraVideoState.Unsupported, false, false)]
    public async Task WhenStateChanges_ThenNewImagesAreOnlyAskedForWhenTheBrowserCannotPlayTheVideo(
        CameraVideoState state, bool isPaused, bool showsOnlyLatest)
    {
        // Arrange
        var view = RenderView();

        // Act
        await ReportAsync(view, state);

        // Assert
        var images = view.FindComponent<CameraImageView>().Instance;
        Assert.Equal(isPaused, images.IsPaused);
        Assert.Equal(showsOnlyLatest, images.ShowsOnlyLatest);
    }

    [Fact]
    public async Task WhenSameStateIsReportedAgain_ThenTheViewDoesNotRender()
    {
        // Arrange
        var view = RenderView();
        await ReportAsync(view, CameraVideoState.Error, "The camera did not answer.");
        var renderCount = view.RenderCount;

        // Act
        await ReportAsync(view, CameraVideoState.Error, "The camera did not answer.");

        // Assert
        Assert.Equal(renderCount, view.RenderCount);
    }

    [Fact]
    public void WhenViewIsPausedAndGoesOn_ThenTheScriptIsToldEachTimeOnce()
    {
        // Arrange
        var view = RenderView();

        // Act
        view.Render(parameters => parameters.Add(component => component.IsPaused, true));
        view.Render(parameters => parameters.Add(component => component.IsPaused, true));
        view.Render(parameters => parameters.Add(component => component.IsPaused, false));

        // Assert
        Assert.Equal(["setPaused", "setPaused"], _script.Calls.Where(call => call != "refresh"));
    }

    [Fact]
    public void WhenScriptCannotBeToldToPause_ThenTheNextRenderRepeatsIt()
    {
        // Arrange
        var view = RenderView();
        _script.Failure = new TaskCanceledException();
        view.Render(parameters => parameters.Add(component => component.IsPaused, true));
        _script.Failure = null;

        // Act
        view.Render(parameters => parameters.Add(component => component.IsPaused, true));
        view.Render(parameters => parameters.Add(component => component.IsPaused, true));

        // Assert
        Assert.Equal(["setPaused", "setPaused"], _script.Calls.Where(call => call != "refresh"));
    }

    [Fact]
    public async Task WhenViewIsPausedWhileItsScriptStarts_ThenTheScriptIsToldAfterwards()
    {
        // Arrange
        var start = new TaskCompletionSource();
        _module.Running = start.Task;
        var view = RenderView();
        view.Render(parameters => parameters.Add(component => component.IsPaused, true));

        // Act
        start.SetResult();

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => _script.Calls.Contains("setPaused"));
    }

    [Fact]
    public void WhenNoResolutionIsWanted_ThenOnlyImagesShow()
    {
        // Act
        var view = RenderView(resolution: null);

        // Assert
        Assert.Empty(view.FindAll("video"));
        Assert.Null(_video);
        Assert.DoesNotContain("playVideo", _module.Calls);
        Assert.False(view.FindComponent<CameraImageView>().Instance.ShowsOnlyLatest);
    }

    [Fact]
    public async Task WhenScriptDoesNotStart_ThenImagesShowInPlaceOfTheVideo()
    {
        // Arrange
        _module.Failure = new JSException("The script is broken");

        // Act
        var view = RenderView();

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => _video?.State == CameraVideoState.Unsupported);
        Assert.False(view.FindComponent<CameraImageView>().Instance.ShowsOnlyLatest);
    }

    [Fact]
    public async Task WhenAnswerOfTheStartIsLostAfterTheVideoPlays_ThenItStaysLive()
    {
        // Arrange
        var start = new TaskCompletionSource();
        _module.Running = start.Task;
        var view = RenderView();
        await ReportAsync(view, CameraVideoState.Live);

        // Act
        start.SetCanceled();
        await view.InvokeAsync(() => { }); // After what the view does with the failure

        // Assert
        Assert.Equal(CameraVideoState.Live, _video?.State);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenViewIsGone_ThenItsScriptIsStoppedAndReleased(bool isGoneBeforeTheScriptHasStarted)
    {
        // Arrange
        var start = new TaskCompletionSource();
        if (isGoneBeforeTheScriptHasStarted)
        {
            _module.Running = start.Task;
        }

        RenderView();

        // Act
        await DisposeComponentsAsync();
        start.SetResult();

        // Assert: both scripts of the view, that of the video and that of its images.
        await AsyncTestHelpers.WaitUntilAsync(() => _script.Calls.Count(call => call == "dispose") == 2);
        Assert.True(_script.IsReleased);
        Assert.True(_module.IsReleased);
    }

    private IRenderedComponent<CameraVideoView> RenderView(VideoResolution? resolution = VideoResolution.Full) =>
        Render<CameraVideoView>(parameters => parameters
            .Add(component => component.Source, _camera)
            .Add(component => component.Resolution, resolution)
            .Add(component => component.ChildContent, status =>
            {
                _video = status.Video;
                return string.Empty;
            }));

    private static Task<string?> ReportAsync(IRenderedComponent<CameraVideoView> view, CameraVideoState state, string? error = null) =>
        view.InvokeAsync(() => view.Instance.Report(state, error));
}
