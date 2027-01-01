using Bunit;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Cameras.Abstractions;
using HomeBlaze.Cameras.Abstractions.Video;
using HomeBlaze.Cameras.Components.Images;
using HomeBlaze.Cameras.Components.LiveVideo;
using HomeBlaze.Cameras.Components.Tests.LiveVideo;
using HomeBlaze.Components.Abstractions.Attributes;
using HomeBlaze.Components.Abstractions.TimeZones;
using HomeBlaze.Components.Tests.Access;
using HomeBlaze.Services;
using HomeBlaze.Services.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using MudBlazor.Services;
using Namotion.Devices.RtspCameras;
using Namotion.Devices.RtspCameras.Tests.Testing;
using Xunit;

namespace HomeBlaze.Cameras.Components.Tests;

public class CameraTileWidgetTests : BunitContext
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 1, 1, 14, 32, 0, TimeSpan.Zero));
    private readonly TimeZoneDisplayService _timeZone = new();
    private readonly TestCameraViewer _viewer = new();
    private readonly TestUserPermissions _permissions = new();
    private readonly TestHome _home;

    public CameraTileWidgetTests()
    {
        var context = TestSubjects.CreateContext();
        _home = new TestHome(context) { Camera = new TestCamera(), Doorbell = new TestImageProvider(), Garage = new TestHome() };
        _timeZone.SetResolved(TimeZonePreference.Automatic, TimeZoneInfo.Utc);

        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddLogging();
        Services.AddMudLocalization();
        Services.AddSingleton<TimeProvider>(_time);
        Services.AddSingleton<ITimeZoneDisplay>(_timeZone);
        Services.AddSingleton<ICameraViewer>(_viewer);
        Services.AddSingleton<IUserPermissions>(_permissions);
        Services.AddSingleton(new SubjectPathResolver(context, () => _home));
    }

    [Theory]
    [InlineData("/Camera", null, "Driveway")]
    [InlineData("/Doorbell", null, "Doorbell")]
    [InlineData("/Camera", "Front yard", "Front yard")]
    public void WhenPathLeadsToAnImageSource_ThenTheLabelIsItsTitleOrTheOneOfTheTile(string path, string? label, string expected)
    {
        // Act
        var widget = RenderTile(new CameraTile { Path = path, Label = label });

        // Assert
        Assert.Equal(expected, GetLabel(widget));
        Assert.Empty(widget.FindAll("[data-testid=camera-tile-warning]"));
        Assert.Single(widget.FindAll("[data-testid=camera-image-placeholder]"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void WhenSourceHasNoTitle_ThenTheLabelIsItsPath(string? title)
    {
        // Arrange
        _home.Camera = new TestCamera { Title = title };

        // Act
        var widget = RenderTile(new CameraTile { Path = "/Camera" });

        // Assert
        Assert.Equal("/Camera", GetLabel(widget));
    }

    [Theory]
    [InlineData(null, "No camera is selected.")]
    [InlineData("/Missing", "No camera at the path: /Missing")]
    [InlineData("/Garage", "No camera at the path: /Garage")]
    [InlineData("/Broken/Camera", "No camera at the path: /Broken/Camera")]
    public void WhenPathLeadsToNoImageSource_ThenTheTileSaysSo(string? path, string expected)
    {
        // Act
        var widget = RenderTile(new CameraTile { Path = path });

        // Assert
        Assert.Equal(expected, widget.Find("[data-testid=camera-tile-message]").TextContent);
        Assert.Empty(widget.FindAll("[data-testid=camera-tile-label]"));
        Assert.Empty(widget.FindComponents<CameraImageView>());
    }

    [Fact]
    public void WhenTileWithALabelHasNoCamera_ThenBothTheLabelAndTheReasonShow()
    {
        // Act
        var widget = RenderTile(new CameraTile { Label = "Front yard" });

        // Assert
        Assert.Equal("Front yard", GetLabel(widget));
        Assert.Equal("No camera is selected.", widget.Find("[data-testid=camera-tile-message]").TextContent);
    }

    [Fact]
    public void WhenLiveTileLeadsToASourceWithoutVideo_ThenTheTileSaysSo()
    {
        // Act
        var widget = RenderTile(new CameraTile { Path = "/Doorbell", Mode = CameraTileMode.Live });

        // Assert
        Assert.Equal("Doorbell", GetLabel(widget));
        Assert.Equal("No live video at the path: /Doorbell", widget.Find("[data-testid=camera-tile-message]").TextContent);
        Assert.Empty(widget.FindComponents<CameraVideoView>());
    }

    [Theory]
    [InlineData(CameraTileMode.Snapshot, null)]
    [InlineData(CameraTileMode.Live, VideoResolution.Low)]
    public void WhenModeIsSet_ThenOnlyALiveTilePlaysTheVideoInLowResolution(CameraTileMode mode, VideoResolution? expected)
    {
        // Arrange
        _home.Video = new TestLiveCamera();
        var tile = new CameraTile { Path = "/Video", Interval = TimeSpan.FromMinutes(2) };

        // Act
        var widget = RenderTile(tile);
        tile.Mode = mode;
        widget.Render();

        // Assert
        var view = widget.FindComponent<CameraVideoView>().Instance;
        Assert.Equal(expected, view.Resolution);
        Assert.Equal(TimeSpan.FromMinutes(2), view.Interval);
        Assert.Equal(expected is null ? 0 : 1, widget.FindAll("video").Count);
    }

    [Fact]
    public async Task WhenStateOfTheVideoChanges_ThenTheTileShowsIt()
    {
        // Arrange
        var capturedAt = _time.GetUtcNow() - TimeSpan.FromHours(1);
        _home.Video = new TestLiveCamera { LatestImage = TestImageProvider.CreateImage(capturedAt) };
        var widget = RenderTile(new CameraTile { Path = "/Video", Mode = CameraTileMode.Live });
        await RefreshAsync(widget);

        // Act & Assert
        Assert.Equal("Connecting 13:32", GetCaption(widget));

        // Act & Assert
        await ReportAsync(CameraVideoState.Live);
        Assert.Equal("Live", GetCaption(widget));

        // Act & Assert
        await ReportAsync(CameraVideoState.Error, "The camera did not answer.");
        Assert.Equal("Retrying 13:32", GetCaption(widget));
        Assert.Equal(
            "The camera did not answer. Retrying. Time of the picture: 13:32",
            widget.Find("[data-testid=camera-tile-warning]").GetAttribute("aria-label"));

        // Act & Assert
        await ReportAsync(CameraVideoState.Unsupported);
        Assert.Equal("No live video 13:32", GetCaption(widget));
        Assert.Equal(
            "This browser cannot play the live video, so it shows pictures.",
            widget.Find("[data-testid=camera-tile-button]").GetAttribute("title"));

        Task ReportAsync(CameraVideoState state, string? error = null) =>
            widget.InvokeAsync(() => widget.FindComponent<CameraVideoView>().Instance.Report(state, error));

        static string GetCaption(IRenderedComponent<CameraTileWidget> widget) => string.Join(' ', widget
            .FindAll("[data-testid=camera-video-badge], [data-testid=camera-tile-time]").Select(element => element.TextContent));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(999)]
    public void WhenIntervalIsShorterThanASecond_ThenTheTileShowsAnArgumentError(int milliseconds)
    {
        // Act
        var widget = RenderTile(new CameraTile { Path = "/Camera", Interval = TimeSpan.FromMilliseconds(milliseconds) });

        // Assert
        Assert.Contains("The interval must be at least 1 second.", widget.Find("[data-testid=widget-argument-error]").TextContent);
        Assert.Empty(widget.FindComponents<CameraImageView>());
    }

    [Fact]
    public async Task WhenPictureIsOfToday_ThenOnlyItsTimeShowsAndOtherwiseAlsoItsDate()
    {
        // Arrange
        var today = _time.GetUtcNow() - TimeSpan.FromSeconds(10);
        var yesterday = today - TimeSpan.FromDays(1);
        _home.Camera!.LatestImage = TestImageProvider.CreateImage(today);
        var widget = RenderTile(new CameraTile { Path = "/Camera" });

        // Act & Assert
        await RefreshAsync(widget);
        Assert.Equal("14:31", GetTime(widget));

        // Act & Assert
        _home.Camera.LatestImage = TestImageProvider.CreateImage(yesterday);
        await RefreshAsync(widget);
        Assert.Equal(yesterday.ToString("g"), GetTime(widget));
    }

    [Fact]
    public async Task WhenADayPassesWithTheSamePicture_ThenItsDateShows()
    {
        // Arrange
        var capturedAt = _time.GetUtcNow();
        var image = TestImageProvider.CreateImage(capturedAt);
        _home.Doorbell!.Answer = _ => Task.FromResult<Image?>(image);
        var widget = RenderTile(new CameraTile { Path = "/Doorbell" });
        await RefreshAsync(widget);
        var timeBefore = GetTime(widget);

        // Act
        _time.Advance(TimeSpan.FromHours(12));
        await RefreshAsync(widget);

        // Assert
        Assert.Equal("14:32", timeBefore);
        Assert.Equal(capturedAt.ToString("g"), GetTime(widget));
    }

    [Fact]
    public async Task WhenRequestFails_ThenTheButtonNamesTheSourceAndItsTooltipTheErrorAndTheTimeOfThePicture()
    {
        // Arrange
        _home.Camera!.LatestImage = TestImageProvider.CreateImage(_time.GetUtcNow() - TimeSpan.FromHours(1));
        _home.Camera.Capture = () => throw new CameraException("The camera did not answer.");
        var widget = RenderTile(new CameraTile { Path = "/Camera" });

        // Act
        await RefreshAsync(widget);

        // Assert
        const string expected = "The camera did not answer. Time of the picture: 13:32";
        var button = widget.Find("[data-testid=camera-tile-button]");
        Assert.Equal("Show Driveway in full screen", button.GetAttribute("aria-label"));
        Assert.Equal(expected, button.GetAttribute("title"));
        Assert.Equal(expected, widget.Find("[data-testid=camera-tile-warning]").GetAttribute("aria-label"));
    }

    [Fact]
    public async Task WhenPathChanges_ThenTheTimeOfTheOldPictureIsGoneAndItsLatePictureIsDropped()
    {
        // Arrange
        _home.Camera!.LatestImage = TestImageProvider.CreateImage(_time.GetUtcNow());
        var tile = new CameraTile { Path = "/Camera" };
        var widget = RenderTile(tile);
        var view = widget.FindComponent<CameraImageView>().Instance;
        await RefreshAsync(widget);

        // Act
        tile.Path = "/Doorbell";
        widget.Render();

        // Assert
        Assert.Equal("Doorbell", GetLabel(widget));
        Assert.Empty(widget.FindAll("[data-testid=camera-tile-time]"));
        Assert.Null(await widget.InvokeAsync(() => view.RefreshAsync(0)));
    }

    [Fact]
    public async Task WhenTileIsClicked_ThenItsSourceShowsOnceInFullScreenAndTheTilePausesUntilThatCloses()
    {
        // Arrange
        var widget = RenderTile(new CameraTile { Path = "/Doorbell" });
        var button = widget.Find("[data-testid=camera-tile-button]");

        // Act
        var firstClick = button.ClickAsync(new MouseEventArgs());
        var secondClick = button.ClickAsync(new MouseEventArgs());

        // Assert
        Assert.Same(_home.Doorbell, Assert.Single(_viewer.Sources));
        Assert.True(widget.FindComponent<CameraImageView>().Instance.IsPaused);

        // Act
        _viewer.Close();
        await Task.WhenAll(firstClick, secondClick);

        // Assert
        Assert.False(widget.FindComponent<CameraImageView>().Instance.IsPaused);
    }

    [Fact]
    public async Task WhenTileHasALabel_ThenFullScreenGetsItAsTheTitle()
    {
        // Arrange
        var widget = RenderTile(new CameraTile { Path = "/Camera", Label = "Front yard" });

        // Act
        var click = widget.Find("[data-testid=camera-tile-button]").ClickAsync(new MouseEventArgs());

        // Assert
        Assert.Equal("Front yard", Assert.Single(_viewer.Titles));
        _viewer.Close();
        await click;
    }

    [Fact]
    public async Task WhenFullScreenFails_ThenTheTileIsNotPausedAnymore()
    {
        // Arrange
        var widget = RenderTile(new CameraTile { Path = "/Doorbell" });
        var click = widget.Find("[data-testid=camera-tile-button]").ClickAsync(new MouseEventArgs());
        var wasPaused = widget.FindComponent<CameraImageView>().Instance.IsPaused;

        // Act: the circuit survives only this exception, any other one ends it.
        _viewer.Fail(new OperationCanceledException());
        await click;
        widget.Render();

        // Assert
        Assert.True(wasPaused);
        Assert.False(widget.FindComponent<CameraImageView>().Instance.IsPaused);
    }

    [Fact]
    public async Task WhenCameraIsStopped_ThenTheTileShowsThatLikeAnyOtherFailure()
    {
        // Arrange
        var camera = TestSubjects.Register(new RtspCamera(NullLogger<RtspCamera>.Instance));
        var widget = Render<CameraWidget>(parameters => parameters.Add(component => component.Subject, camera));
        var view = widget.FindComponent<CameraImageView>().Instance;

        // Act
        var update = await widget.InvokeAsync(() => view.RefreshAsync(0));

        // Assert
        Assert.Equal("The camera is not running.", widget.Find("[data-testid=camera-tile-button]").GetAttribute("title"));
        Assert.Single(widget.FindAll("[data-testid=camera-tile-warning]"));
        Assert.Equal(60000, update!.Delay);
    }

    [Theory]
    [InlineData("/Camera", true)]
    [InlineData("/Missing", false)]
    public void WhenPageIsEditedOrThereIsNoSource_ThenTheTileIsNoButton(string path, bool isEditing)
    {
        // Act
        var widget = RenderTile(new CameraTile { Path = path }, isEditing);

        // Assert
        Assert.Empty(widget.FindAll("button"));
        Assert.Single(widget.FindAll("[data-testid=camera-tile]"));
    }

    [Fact]
    public async Task WhenCameraItselfIsShown_ThenItLooksLikeATileWithAnIntervalOf15Seconds()
    {
        // Arrange
        var camera = TestSubjects.Register(new RtspCamera(NullLogger<RtspCamera>.Instance) { Name = "Garden" });

        // Act
        var widget = Render<CameraWidget>(parameters => parameters.Add(component => component.Subject, camera));
        var click = widget.Find("[data-testid=camera-tile-button]").ClickAsync(new MouseEventArgs());

        // Assert
        Assert.Equal("Garden", widget.Find("[data-testid=camera-tile-label]").TextContent);
        Assert.Equal(TimeSpan.FromSeconds(15), widget.FindComponent<CameraImageView>().Instance.Interval);
        Assert.Same(camera, Assert.Single(_viewer.Sources));
        _viewer.Close();
        await click;
    }

    [Fact]
    public void WhenSubjectIsACameraOfAnyLibrary_ThenItsWidgetShowsItWithItsTitle()
    {
        // Arrange
        var registry = new SubjectComponentRegistry(new TypeProvider().AddAssembly(typeof(CameraWidget).Assembly));

        // Act
        var registration = registry.GetComponent(typeof(TestCamera), SubjectComponentType.Widget);
        var widget = Render<CameraWidget>(parameters => parameters.Add(component => component.Subject, TestSubjects.Register(new TestCamera())));

        // Assert
        Assert.Equal(typeof(CameraWidget), registration?.ComponentType);
        Assert.Equal("Driveway", widget.Find("[data-testid=camera-tile-label]").TextContent);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void WhenCameraHasNoTitle_ThenItsWidgetShowsTheNameOfItsType(string? title)
    {
        // Act
        var widget = Render<CameraWidget>(parameters => parameters.Add(component => component.Subject, TestSubjects.Register(new TestCamera { Title = title })));

        // Assert
        Assert.Equal("TestCamera", widget.Find("[data-testid=camera-tile-label]").TextContent);
    }

    private IRenderedComponent<CameraTileWidget> RenderTile(CameraTile tile, bool isEditing = false) => Render<CameraTileWidget>(
        parameters => parameters.Add(component => component.Subject, tile).AddCascadingValue("IsEditing", isEditing));

    // As the script does: the second call says that the browser shows the picture of the first one.
    private static Task RefreshAsync(IRenderedComponent<CameraTileWidget> widget) => widget.InvokeAsync(async () =>
    {
        var view = widget.FindComponent<CameraImageView>().Instance;
        var update = await view.RefreshAsync(0);
        await view.RefreshAsync(update!.Id);
    });

    private static string GetLabel(IRenderedComponent<CameraTileWidget> widget) => widget.Find("[data-testid=camera-tile-label]").TextContent;

    private static string GetTime(IRenderedComponent<CameraTileWidget> widget) => widget.Find("[data-testid=camera-tile-time]").TextContent;
}
