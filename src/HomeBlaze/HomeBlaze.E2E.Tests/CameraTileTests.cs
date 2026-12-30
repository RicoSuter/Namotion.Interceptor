using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.E2E.Tests.Infrastructure;
using HomeBlaze.Storage;
using HomeBlaze.Storage.Files;
using Microsoft.Playwright;
using Namotion.Devices.RtspCameras;
using Namotion.Devices.RtspCameras.H264;
using Namotion.Devices.RtspCameras.Tests.Testing;
using Namotion.Interceptor.Testing;

namespace HomeBlaze.E2E.Tests;

/// <summary>
/// E2E tests for the camera tile and the dialog that shows a camera in full screen, against a camera on the loopback
/// interface. With the environment variable <c>CAMERA_SCREENSHOTS</c> naming a folder, they save pictures of both there.
/// </summary>
[Collection(nameof(PlaywrightCollection))]
[Trait("Category", "Integration")]
public class CameraTileTests : IAsyncLifetime
{
    // A page of the test data that tests may overwrite.
    private const string PageName = "Scratch.md";

    private const string Password = "correct-horse-battery";

    // Longer than any test, so that a second picture has another cause than the interval.
    private const string LongInterval = "01:00:00";
    private const string ShortInterval = "00:00:01";

    private const string ScrollAway = "() => document.getElementById('below').scrollIntoView()";
    private const string ScrollBack = "() => document.querySelector('[data-testid=camera-tile]').scrollIntoView()";

    // A headless browser reports every tab as visible, so the page is told otherwise.
    private const string GoToBackground =
        "() => { Object.defineProperty(document, 'visibilityState', { value: 'hidden', configurable: true }); document.dispatchEvent(new Event('visibilitychange')); }";
    private const string GoToForeground = "() => { delete document.visibilityState; document.dispatchEvent(new Event('visibilitychange')); }";

    private const string LeavePage = "() => Blazor.navigateTo('/pages/Demo/Anchors.md')";
    private const string ReturnToPage = $"() => Blazor.navigateTo('/pages/Demo/{PageName}')";

    private readonly PlaywrightFixture _fixture;
    private readonly TestRtspServer _server;
    private StoredSubject<RtspCamera> _camera = null!;
    private int _callCount;

    public CameraTileTests(PlaywrightFixture fixture)
    {
        _fixture = fixture;
        _server = new TestRtspServer { Username = "viewer", Password = Password };
    }

    public async Task InitializeAsync() =>
        _camera = await _fixture.AddStoredSubjectAsync<RtspCamera>(camera =>
        {
            camera.Name = "Driveway";
            camera.StreamUrl = _server.Url.ToString();
            camera.Username = _server.Username;
            camera.Password = Password;
        });

    public async Task DisposeAsync()
    {
        await _camera.DisposeAsync();
        await _server.DisposeAsync();
    }

    [Theory]
    [InlineData(390, 844, true)]
    [InlineData(844, 390, true)]
    [InlineData(820, 1180, true)]
    [InlineData(1180, 820, true)]
    [InlineData(1440, 900, false)]
    public async Task WhenScreenHasTheSizeOfADevice_ThenTilesAndDialogFitAndShowThePicture(int width, int height, bool isTouch)
    {
        // Arrange
        var page = await OpenPageAsync(
            $"""
            :: HomeBlaze.Components.GridLayout#cameras Rows=1 Columns=3 CellAspectRatio=1:1
            ::: Cell Row=0 Column=0
            :::: {CreateTile(LongInterval, "Fit=Crop")}
            ::: Cell Row=0 Column=1
            :::: {CreateTile(LongInterval, "Fit=Whole")}
            ::: Cell Row=0 Column=2
            :::: {CreateTile(LongInterval, "Fit=Stretch")}
            ::

            :: HomeBlaze.Components.Widget Path="/{_camera.Name}"
            ::
            """,
            new() { ViewportSize = new() { Width = width, Height = height }, HasTouch = isTouch, IsMobile = isTouch });
        var tiles = page.GetByTestId("camera-tile");

        // Assert
        await Assertions.Expect(tiles).ToHaveCountAsync(4);
        string[] fits = ["cover", "contain", "fill", "cover"];
        for (var index = 0; index < fits.Length; index++)
        {
            var tile = tiles.Nth(index);
            await tile.ScrollIntoViewIfNeededAsync();
            await RtspCameraSetupTests.ExpectPictureAsync(Picture(tile));
            await Assertions.Expect(Picture(tile)).ToHaveCSSAsync("object-fit", fits[index]);
            await ExpectToBePressableAsync(TileButton(tile));
        }

        if (width == 390)
        {
            // Only here the tiles of the grid are narrower than 160 pixels, where a date stays but a time of today does not.
            var time = tiles.First.GetByTestId("camera-tile-time");
            await Assertions.Expect(time).ToBeHiddenAsync();
            await time.EvaluateAsync("time => time.classList.add('camera-tile-date')");
            await Assertions.Expect(time).ToBeVisibleAsync();
        }

        await ExpectNoHorizontalScrollingAsync();
        await tiles.First.EvaluateAsync("tile => tile.scrollIntoView({ block: 'end' })");
        await RtspCameraSetupTests.SaveScreenshotAsync(page, $"{width}x{height}-tile");

        // Act
        await (isTouch ? TileButton(tiles.First).TapAsync() : TileButton(tiles.First).ClickAsync());

        // Assert
        var dialog = page.GetByTestId("camera-dialog");
        var closeButton = dialog.GetByTestId("camera-dialog-close");
        await RtspCameraSetupTests.ExpectPictureAsync(Picture(dialog));
        await Assertions.Expect(Picture(dialog)).ToHaveJSPropertyAsync("naturalHeight", 360);
        await Assertions.Expect(Picture(dialog)).ToHaveCSSAsync("object-fit", "contain");
        await Assertions.Expect(dialog.GetByTestId("camera-dialog-title")).ToHaveTextAsync("Driveway");
        await Assertions.Expect(dialog.GetByTestId("camera-dialog-time")).ToBeInViewportAsync(new() { Ratio = 1 });
        await Assertions.Expect(closeButton).ToBeInViewportAsync(new() { Ratio = 1 });
        await ExpectNoHorizontalScrollingAsync();

        // The dialog grows to its size with an animation. Then its picture has all the room that the line with the title
        // leaves, so nothing covers it or cuts it off.
        await page.Locator(".mud-dialog").EvaluateAsync("async dialog => { await Promise.all(dialog.getAnimations().map(animation => animation.finished)); }");
        var boxes = await PageGeometry.GetBoxesAsync(
            Picture(dialog), dialog.GetByTestId("camera-dialog-title"), dialog.GetByTestId("camera-dialog-time"), closeButton);
        var (picture, title, timeBox, close) = (boxes[0], boxes[1], boxes[2], boxes[3]);
        await ExpectToBePressableAsync(closeButton);
        Assert.InRange(title.Left, 0, title.Right);
        Assert.InRange(timeBox.Left, title.Right, timeBox.Right);
        Assert.InRange(close.Left, timeBox.Right, close.Right);
        Assert.All(boxes[1..], box => Assert.InRange(box.Top, 0, picture.Top));
        Assert.Equal(0, picture.Left, tolerance: 1);
        Assert.Equal(width, picture.Right, tolerance: 1);
        Assert.Equal(close.Bottom, picture.Top, tolerance: 1);
        Assert.Equal(height, picture.Bottom, tolerance: 1);
        await RtspCameraSetupTests.SaveScreenshotAsync(page, $"{width}x{height}-dialog");

        // Act
        await (isTouch ? closeButton.TapAsync() : closeButton.ClickAsync());

        // Assert
        await Assertions.Expect(page.GetByRole(AriaRole.Dialog)).ToHaveCountAsync(0);

        async Task ExpectToBePressableAsync(ILocator button)
        {
            var box = await PageGeometry.GetBoxAsync(button);
            Assert.True(box is { Width: >= 40, Height: >= 40 }, $"The button is only {box.Width}x{box.Height} pixels large.");
            Assert.InRange(box.Left, 0, width);
            Assert.InRange(box.Right, 0, width);
        }

        async Task ExpectNoHorizontalScrollingAsync() =>
            Assert.InRange(await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth"), 0, width);
    }

    [Fact]
    public async Task WhenIntervalPasses_ThenTheTileShowsANewPicture()
    {
        // Arrange
        var page = await OpenTileAsync(ShortInterval);
        var source = await GetPictureSourceAsync(page);

        // Act & Assert
        await ExpectNewPictureAsync(page, source);
        Assert.False(
            await page.EvaluateAsync<bool>("source => fetch(source).then(() => true, () => false)", source),
            "The browser still holds the picture before.");
    }

    [Fact]
    public async Task WhenPictureIsCapturedElsewhere_ThenTheTileShowsItBeforeItsIntervalEnds()
    {
        // Arrange
        var page = await OpenTileAsync(LongInterval);
        var source = await GetPictureSourceAsync(page);

        // Act
        await _camera.Subject.CaptureImageAsync(CancellationToken.None);

        // Assert
        await ExpectNewPictureAsync(page, source);
    }

    [Theory]
    [InlineData(ScrollAway, ScrollBack)]
    [InlineData(GoToBackground, GoToForeground)]
    [InlineData(LeavePage, ReturnToPage)]
    public async Task WhenTileIsNotVisible_ThenItAsksForNoPictureUntilItIsVisibleAgain(string hide, string show)
    {
        // Arrange
        var page = await OpenTileAsync(ShortInterval);

        // Act
        await page.EvaluateAsync(hide);

        // Assert
        await WaitUntilNoPictureIsAskedForAsync();

        // Act
        var connectionCount = _server.ConnectionCount;
        await page.EvaluateAsync(show);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => _server.ConnectionCount > connectionCount, message: "The visible tile asked for no picture");
        await RtspCameraSetupTests.ExpectPictureAsync(Picture(page.GetByTestId("camera-tile")));
    }

    [Fact]
    public async Task WhenTileHasToRefreshDuringACall_ThenTheNextCallWaitsForItsAnswer()
    {
        // Arrange: the call has no answer while the decoder is held, however long the test takes.
        await KeyFrameDecoder.Gate.WaitAsync();
        try
        {
            var page = await OpenPageAsync(CreateTileBlock(LongInterval));
            await WaitForFirstCallAsync();

            // Act
            await page.EvaluateAsync("() => { for (let index = 0; index < 3; index++) { document.dispatchEvent(new Event('visibilitychange')); } }");

            // Assert: the click is sent to the server after any call of the tile, so once it is answered, all calls are counted.
            await page.GetByTestId("edit-mode-menu").ClickAsync();
            await Assertions.Expect(page.Locator(".mud-popover-open")).ToBeVisibleAsync();
            Assert.Equal(1, Volatile.Read(ref _callCount));
        }
        finally
        {
            // Act
            KeyFrameDecoder.Gate.Release();
        }

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => Volatile.Read(ref _callCount) > 1, message: "The tile did not call again");
    }

    [Fact]
    public async Task WhenSeveralCamerasGetPicturesAtTheSameTime_ThenEachTileShowsItsOwn()
    {
        // Arrange: the cameras have no address, so they keep the pictures that the test gives them and take none.
        const int cameraCount = 6;
        var cameras = new List<StoredSubject<RtspCamera>>();
        try
        {
            for (var index = 0; index < cameraCount; index++)
            {
                cameras.Add(await _fixture.AddStoredSubjectAsync<RtspCamera>(camera => camera.Name = "Garden"));
            }

            SetPictures(100);
            var tiles = cameras.Select(camera => $":: HomeBlaze.Cameras.Components.CameraTile Path=\"/{camera.Name}\" Interval={LongInterval}\n::");
            var page = await OpenPageAsync(string.Join("\n\n", tiles), new() { ViewportSize = new() { Width = 390, Height = 1600 } });
            await ExpectPicturesAsync(100);

            // Act & Assert
            for (var width = 200; width <= 1000; width += 100)
            {
                SetPictures(width);
                await ExpectPicturesAsync(width);
            }

            async Task ExpectPicturesAsync(int width)
            {
                for (var index = 0; index < cameraCount; index++)
                {
                    await Assertions.Expect(Picture(page.GetByTestId("camera-tile").Nth(index))).ToHaveJSPropertyAsync("naturalWidth", width + index);
                }
            }
        }
        finally
        {
            foreach (var camera in cameras)
            {
                await camera.DisposeAsync();
            }
        }

        // Each picture has a width of its own, by which the test recognizes it.
        void SetPictures(int width)
        {
            for (var index = 0; index < cameraCount; index++)
            {
                cameras[index].Subject.LatestImage = new Image
                {
                    Data = Encoding.UTF8.GetBytes($"<svg xmlns='http://www.w3.org/2000/svg' width='{width + index}' height='90'><rect width='100%' height='100%' fill='teal'/></svg>"),
                    ContentType = "image/svg+xml",
                    CapturedAt = DateTimeOffset.UtcNow
                };
            }
        }
    }

    [Fact]
    public async Task WhenBrowserStallsWhileAPictureIsOnItsWay_ThenThePageGoesOnAfterwards()
    {
        // Arrange
        IPage page;
        ICDPSession debugger;
        await KeyFrameDecoder.Gate.WaitAsync();
        try
        {
            page = await OpenPageAsync(CreateTileBlock(LongInterval));
            await WaitForFirstCallAsync();
            debugger = await page.Context.NewCDPSessionAsync(page);
            await debugger.SendAsync("Debugger.enable");

            // Act: the script of the page stands still, as on a suspended phone.
            await debugger.SendAsync("Debugger.pause");
        }
        finally
        {
            KeyFrameDecoder.Gate.Release();
        }

        await AsyncTestHelpers.WaitUntilAsync(() => _camera.Subject.LatestImage is not null, message: "The camera took no picture");

        // A fixed wait, because ASP.NET Core gives a browser 10 seconds to fetch a stream and has no setting for it.
        await Task.Delay(TimeSpan.FromSeconds(11));
        await debugger.SendAsync("Debugger.resume");
        await debugger.DetachAsync();

        // Assert
        await RtspCameraSetupTests.ExpectPictureAsync(Picture(page.GetByTestId("camera-tile")));
        await Assertions.Expect(page.Locator("#blazor-error-ui")).ToBeHiddenAsync();
        var source = await GetPictureSourceAsync(page);
        await _camera.Subject.CaptureImageAsync(CancellationToken.None);
        await ExpectNewPictureAsync(page, source);
    }

    [Fact]
    public async Task WhenCameraIsCorrectedAfterAFailure_ThenTheTileShowsAPictureWithoutTheWaitAfterAFailure()
    {
        // Arrange
        _camera.Subject.Password = "wrong-password";
        await _camera.Subject.ApplyConfigurationAsync(CancellationToken.None);
        var page = await OpenPageAsync(CreateTileBlock(LongInterval));
        var tile = page.GetByTestId("camera-tile");
        await Assertions.Expect(tile.GetByTestId("camera-tile-warning")).ToBeVisibleAsync();

        // Act
        _camera.Subject.Password = Password;
        await _camera.Subject.ApplyConfigurationAsync(CancellationToken.None);

        // Assert
        await RtspCameraSetupTests.ExpectPictureAsync(Picture(tile));
        await Assertions.Expect(tile.GetByTestId("camera-tile-warning")).ToHaveCountAsync(0);
    }

    [Theory]
    [InlineData("Enter")]
    [InlineData("Space")]
    public async Task WhenDialogIsOpenedWithTheKeyboard_ThenItHasTheFocusAndEscapeGivesItBackToTheTile(string key)
    {
        // Arrange
        var page = await OpenTileAsync(LongInterval);
        var button = TileButton(page.GetByTestId("camera-tile"));
        var dialog = page.GetByRole(AriaRole.Dialog);

        // Act
        await button.PressAsync(key);

        // Assert
        await dialog.WaitForDialogFocusAsync();

        // Act
        await page.Keyboard.PressAsync("Escape");

        // Assert
        await Assertions.Expect(dialog).ToHaveCountAsync(0);
        await Assertions.Expect(button).ToBeFocusedAsync();
    }

    [Fact]
    public async Task WhenTileIsClickedWhileThePageIsEdited_ThenItIsSelectedAndNoDialogOpens()
    {
        // Arrange
        var page = await OpenTileAsync(LongInterval);
        await page.SwitchToInlineModeAsync();

        // Act
        await page.GetByTestId("camera-tile").SelectWidgetAsync();

        // Assert
        await Assertions.Expect(TileButton(page.GetByTestId("camera-tile"))).ToHaveCountAsync(0);
        await Assertions.Expect(page.GetByRole(AriaRole.Dialog)).ToHaveCountAsync(0, new() { Timeout = AssertionTimeouts.Absence });
    }

    [Fact]
    public async Task WhenAnAgentMayEditPageLayout_ThenItCanStillNotPlaceATile()
    {
        // Arrange
        await _fixture.WriteDemoPageAsync(PageName, "Some text.");
        var page = (MarkdownFile)_fixture.GetDemoFolder().Children[PageName];
        using var permission = MarkdownPageLayoutPermission.Enter(true);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<ArgumentException>(
            () => page.ReplaceTextAsync("Some text.", CreateTileBlock(LongInterval), CancellationToken.None));
        Assert.Contains("With the permission to edit page layout", exception.Message);
    }

    private string CreateTile(string interval, string arguments = "") =>
        $"HomeBlaze.Cameras.Components.CameraTile Path=\"/{_camera.Name}\" Interval={interval} {arguments}";

    private string CreateTileBlock(string interval) => $":: {CreateTile(interval)}\n::";

    private static ILocator Picture(ILocator tileOrDialog) => tileOrDialog.GetByTestId("camera-image");

    private static ILocator TileButton(ILocator tile) => tile.GetByTestId("camera-tile-button");

    /// <summary>Opens a page with one tile and room to scroll it away, and waits until the tile shows a picture.</summary>
    private async Task<IPage> OpenTileAsync(string interval)
    {
        var page = await OpenPageAsync($"{CreateTileBlock(interval)}\n\n<div style=\"height: 3000px\"></div>\n\n<div id=\"below\">Below</div>");
        await RtspCameraSetupTests.ExpectPictureAsync(Picture(page.GetByTestId("camera-tile")));
        return page;
    }

    private async Task<IPage> OpenPageAsync(string content, BrowserNewContextOptions? contextOptions = null)
    {
        // First, because it closes the page of the test before, which would show the new content and ask the new camera too.
        var page = await _fixture.CreatePageAsync(contextOptions);
        await _fixture.WriteDemoPageAsync(PageName, $"---\ntitle: Cameras\n---\n\n# Cameras\n\n{content}\n");
        page.WebSocket += (_, webSocket) => webSocket.FrameSent += (_, frame) =>
        {
            var text = frame.Binary is { } binary ? Encoding.Latin1.GetString(binary) : frame.Text ?? string.Empty;
            Interlocked.Add(ref _callCount, Regex.Count(text, "RefreshAsync"));
        };
        await page.GotoAsync($"{_fixture.ServerAddress}pages/Demo/{PageName}");
        await page.WaitUntilInteractiveAsync();
        return page;
    }

    private Task WaitForFirstCallAsync() => AsyncTestHelpers.WaitUntilAsync(
        () => _server.ConnectionCount == 1 && Volatile.Read(ref _callCount) == 1, message: "The tile did not ask for one picture");

    private static Task<string?> GetPictureSourceAsync(IPage page) => Picture(page.GetByTestId("camera-tile")).GetAttributeAsync("src");

    private static async Task ExpectNewPictureAsync(IPage page, string? previousSource)
    {
        var picture = Picture(page.GetByTestId("camera-tile"));
        await Assertions.Expect(picture).Not.ToHaveAttributeAsync("src", previousSource!);
        await RtspCameraSetupTests.ExpectPictureAsync(picture);
    }

    // A call or a capture that runs when the tile is hidden may end, so this waits until three short intervals pass without a
    // new one. An open connection and a new picture count as well, so that a slow capture does not look like a quiet tile.
    private Task WaitUntilNoPictureIsAskedForAsync()
    {
        var last = (CallCount: 0, ConnectionCount: 0, LatestImage: _camera.Subject.LatestImage);
        var quiet = Stopwatch.StartNew();
        return AsyncTestHelpers.WaitUntilAsync(
            () =>
            {
                var current = (Volatile.Read(ref _callCount), _server.ConnectionCount, _camera.Subject.LatestImage);
                if (current != last || _server.OpenConnectionCount > 0)
                {
                    last = current;
                    quiet.Restart();
                }

                return quiet.Elapsed >= TimeSpan.FromSeconds(3);
            },
            message: "The hidden tile still asks for pictures");
    }
}
