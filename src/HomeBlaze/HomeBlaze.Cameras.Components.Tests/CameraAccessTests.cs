using Bunit;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Cameras.Abstractions;
using HomeBlaze.Cameras.Components.FullScreen;
using HomeBlaze.Cameras.Components.Images;
using HomeBlaze.Cameras.Components.LiveVideo;
using HomeBlaze.Cameras.Components.Movement;
using HomeBlaze.Cameras.Components.Tests.LiveVideo;
using HomeBlaze.Cameras.Components.Tests.Movement;
using HomeBlaze.Components.Abstractions.Access;
using HomeBlaze.Components.Abstractions.TimeZones;
using HomeBlaze.Components.Tests.Access;
using HomeBlaze.Services;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;
using Namotion.Interceptor;
using Namotion.Interceptor.Testing;
using Xunit;

namespace HomeBlaze.Cameras.Components.Tests;

/// <summary>What a viewer whose roles hide something of a camera sees and can do.</summary>
public class CameraAccessTests : IAsyncLifetime
{
    private readonly BunitContext _context = new();
    private readonly TestUserPermissions _permissions = new();
    private readonly TestHome _home;

    public CameraAccessTests()
    {
        var context = TestSubjects.CreateContext();
        _home = new TestHome(context) { Camera = new TestCamera { LatestImage = TestImageProvider.CreateImage() }, Doorbell = new TestImageProvider() };
        _context.JSInterop.Mode = JSRuntimeMode.Loose;
        _context.Services.AddMudServices();
        _context.Services.AddSingleton(TimeProvider.System);
        _context.Services.AddSingleton<ITimeZoneDisplay, TimeZoneDisplayService>();
        _context.Services.AddSingleton<IUserPermissions>(_permissions);
        _context.Services.AddSingleton(new SubjectPathResolver(context, () => _home));
        _context.Services.AddCameraViewer();
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _context.DisposeAsync();

    [Fact]
    public void WhenTheLatestImageIsHidden_ThenTheTileSaysSoAndShowsNoPictureAndNoButton()
    {
        // Arrange
        _permissions.CannotRead.Add(TestSubjects.GetMember(_home.Camera!, nameof(ICameraState.LatestImage)));

        // Act
        var tile = RenderTile("/Camera");
        var widget = _context.Render<CameraWidget>(parameters => parameters.Add(component => component.Subject, _home.Camera));

        // Assert
        foreach (var message in new[] { tile.Find("[data-testid=camera-tile-message]"), widget.Find("[data-testid=camera-tile-message]") })
        {
            Assert.Equal(CameraAccess.DeniedMessage, message.TextContent);
        }

        Assert.Empty(tile.FindComponents<CameraImageView>());
        Assert.Empty(widget.FindComponents<CameraImageView>());
        Assert.Empty(tile.FindAll("button"));
    }

    [Theory]
    [InlineData("/Camera")]
    [InlineData("/Doorbell")]
    public void WhenTheSourceIsHidden_ThenTheTileLooksLikeOneWithAPathThatLeadsNowhere(string path)
    {
        // Arrange
        _permissions.NotReadable.Add(path == "/Camera" ? _home.Camera! : _home.Doorbell!);

        // Act
        var tile = RenderTile(path);

        // Assert
        Assert.Equal($"No camera at the path: {path}", tile.Find("[data-testid=camera-tile-message]").TextContent);
        Assert.Empty(tile.FindComponents<CameraImageView>());
    }

    [Fact]
    public void WhenTheTitleIsHidden_ThenTheTileShowsThePathAndTheWidgetTheTypeInItsPlace()
    {
        // Arrange
        _permissions.CannotRead.Add(TestSubjects.GetMember(_home.Camera!, nameof(ITitleProvider.Title)));

        // Act
        var tile = RenderTile("/Camera");
        var widget = _context.Render<CameraWidget>(parameters => parameters.Add(component => component.Subject, _home.Camera));

        // Assert
        Assert.Equal("/Camera", tile.Find("[data-testid=camera-tile-label]").TextContent);
        Assert.Equal(nameof(TestCamera), widget.Find("[data-testid=camera-tile-label]").TextContent);
        Assert.DoesNotContain("Driveway", tile.Markup);
        Assert.DoesNotContain("Driveway", widget.Markup);
    }

    [Fact]
    public async Task WhenTheLatestImageIsHiddenWhileTheTileShows_ThenTheBrowserGetsNoMorePicturesAndTheCameraIsNotAsked()
    {
        // Arrange
        var view = RenderTile("/Camera").FindComponent<CameraImageView>();
        var shown = await view.InvokeAsync(() => view.Instance.RefreshAsync(0));
        var picture = await view.InvokeAsync(() => view.Instance.GetPicture(shown!.Id));

        // Act, before anything renders again
        _permissions.CannotRead.Add(TestSubjects.GetMember(_home.Camera!, nameof(ICameraState.LatestImage)));
        var next = await view.InvokeAsync(() => view.Instance.RefreshAsync(shown!.Id));
        var nextPicture = await view.InvokeAsync(() => view.Instance.GetPicture(shown!.Id));

        // Assert
        Assert.NotNull(picture);
        Assert.Null(next);
        Assert.Null(nextPicture);
        Assert.Equal(0, _home.Camera!.CaptureCount);
    }

    [Fact]
    public async Task WhenTheLatestImageIsHiddenWhileTheCameraTakesAPicture_ThenTheBrowserIsNotToldAboutIt()
    {
        // Arrange
        var capture = new TaskCompletionSource<Image?>();
        _home.Camera!.Capture = () => capture.Task;
        var view = RenderTile("/Camera").FindComponent<CameraImageView>();
        var shown = await view.InvokeAsync(() => view.Instance.RefreshAsync(0));
        Task<CameraImageUpdate?>? refresh = null;
        await view.InvokeAsync(() => { refresh = view.Instance.RefreshAsync(shown!.Id); });

        // Act
        _permissions.CannotRead.Add(TestSubjects.GetMember(_home.Camera, nameof(ICameraState.LatestImage)));
        await view.InvokeAsync(() => capture.SetResult(TestImageProvider.CreateImage()));

        // Assert
        Assert.Null(await refresh!.WaitAsync(TestTimeouts.Default));
        Assert.Equal(1, _home.Camera.CaptureCount);
    }

    [Fact]
    public async Task WhenTheLatestImageIsHidden_ThenTheVideoViewGivesNoAddress()
    {
        // Arrange
        var camera = new TestLiveCamera();
        _home.Video = camera;
        var view = _context.Render<CameraVideoView>(parameters => parameters
            .Add(component => component.Source, camera)
            .Add(component => component.Resolution, Abstractions.Video.VideoResolution.Full));
        var before = await view.InvokeAsync(() => view.Instance.Report(CameraVideoState.Live, null));

        // Act
        _permissions.CannotRead.Add(TestSubjects.GetMember(camera, nameof(ICameraState.LatestImage)));
        var after = await view.InvokeAsync(() => view.Instance.Report(CameraVideoState.Connecting, null));

        // Assert
        Assert.Equal("camera-streams/Video?resolution=full", before);
        Assert.Null(after);
    }

    [Fact]
    public async Task WhenOneOfThePathsOfTheCameraIsHidden_ThenTheAddressOfItsVideoNamesTheOtherOne()
    {
        // Arrange
        var camera = new TestLiveCamera();
        _home.Video = camera;
        _home.Rooms = new() { ["Garden"] = camera };
        _permissions.CannotRead.Add(TestSubjects.GetMember(_home, nameof(TestHome.Video)));
        var view = _context.Render<CameraVideoView>(parameters => parameters
            .Add(component => component.Source, camera)
            .Add(component => component.Resolution, Abstractions.Video.VideoResolution.Full));

        // Act
        var address = await view.InvokeAsync(() => view.Instance.Report(CameraVideoState.Live, null));

        // Assert
        Assert.Equal("camera-streams/Rooms/Garden?resolution=full", address);
    }

    [Fact]
    public async Task WhenTheLatestImageIsHidden_ThenTheFullScreenViewDoesNotOpen()
    {
        // Arrange
        _permissions.CannotRead.Add(TestSubjects.GetMember(_home.Camera!, nameof(ICameraState.LatestImage)));
        var provider = _context.Render<MudDialogProvider>();
        var viewer = _context.Services.GetRequiredService<ICameraViewer>();

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => provider.InvokeAsync(() => viewer.ShowAsync(_home.Camera!, null, CancellationToken.None)));
        Assert.Equal(CameraAccess.DeniedMessage, exception.Message);
        Assert.Empty(provider.FindComponents<CameraDialog>());
    }

    [Fact]
    public async Task WhenTheLatestImageIsHiddenWhileTheFullScreenViewShows_ThenItCloses()
    {
        // Arrange
        var (provider, shown) = await ShowAsync(_home.Camera!);

        // Act & Assert
        _permissions.RaiseChanged();
        await provider.InvokeAsync(() => { });
        Assert.Single(provider.FindComponents<CameraDialog>());

        // Act & Assert
        _permissions.CannotRead.Add(TestSubjects.GetMember(_home.Camera!, nameof(ICameraState.LatestImage)));
        _permissions.RaiseChanged();
        await shown.WaitAsync(TestTimeouts.Default);
        await provider.WaitForAssertionAsync(() => Assert.Empty(provider.FindComponents<CameraDialog>()), TestTimeouts.Default);
        Assert.Equal(0, _permissions.ChangedSubscriberCount);
    }

    [Fact]
    public async Task WhenTheViewerMayNotMoveTheCamera_ThenThereAreNoControlsUntilTheyMay()
    {
        // Arrange
        var camera = new TestMovableCamera();
        camera.Capabilities.SetResult(new() { CanZoom = true });
        _home.Video = camera;
        var move = TestSubjects.GetMember(camera, "Move");
        _permissions.CannotInvoke.Add(move);

        // Act
        var (provider, _) = await ShowAsync(camera);

        // Assert
        Assert.Empty(provider.FindComponents<CameraMovementControls>());
        Assert.Equal(0, camera.CapabilitiesRequestCount);

        // Act
        _permissions.CannotInvoke.Remove(move);
        _permissions.RaiseChanged();

        // Assert
        await provider.WaitForAssertionAsync(() => provider.Find("[data-testid=camera-movement-toggle]"), TestTimeouts.Default);
    }

    [Fact]
    public async Task WhenTheViewerMayNoLongerMoveTheCamera_ThenAPressedButtonMovesNothingAndSaysWhy()
    {
        // Arrange
        var camera = new TestMovableCamera();
        camera.Capabilities.SetResult(new() { CanZoom = true });
        _home.Video = camera;
        var (provider, _) = await ShowAsync(camera);
        await provider.WaitForAssertionAsync(() => provider.Find("[data-testid=camera-movement-toggle]"), TestTimeouts.Default);
        await provider.Find("[data-testid=camera-movement-toggle]").ClickAsync(new());
        var controls = provider.FindComponent<CameraMovementControls>();
        var hasMovedBefore = await controls.InvokeAsync(() => controls.Instance.MoveAsync(CameraMovementDirection.In));

        // Act, before anything renders again
        _permissions.CannotInvoke.Add(TestSubjects.GetMember(camera, "Move"));
        var hasMoved = await controls.InvokeAsync(() => controls.Instance.MoveAsync(CameraMovementDirection.In));

        // Assert
        Assert.True(hasMovedBefore);
        Assert.False(hasMoved);
        Assert.Single(camera.Calls);
        Assert.Equal(AccessDeniedTexts.Invoke, provider.Find("[data-testid=camera-movement-error]").TextContent);
    }

    private IRenderedComponent<CameraTileWidget> RenderTile(string path) =>
        _context.Render<CameraTileWidget>(parameters => parameters.Add(component => component.Subject, new CameraTile { Path = path }));

    private async Task<(IRenderedComponent<MudDialogProvider> Provider, Task Shown)> ShowAsync(IImageProvider source)
    {
        var provider = _context.Render<MudDialogProvider>();
        var viewer = _context.Services.GetRequiredService<ICameraViewer>();
        Task? shown = null;
        await provider.InvokeAsync(() => { shown = viewer.ShowAsync(source, null, CancellationToken.None); });
        await provider.WaitForAssertionAsync(() => provider.FindComponent<CameraDialog>(), TestTimeouts.Default);
        return (provider, shown!);
    }
}
