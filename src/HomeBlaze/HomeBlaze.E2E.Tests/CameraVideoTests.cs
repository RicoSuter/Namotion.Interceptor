using System.Buffers;
using System.Buffers.Binary;
using System.Text.RegularExpressions;
using HomeBlaze.Abstractions;
using HomeBlaze.Cameras.Abstractions.Video;
using HomeBlaze.E2E.Tests.Infrastructure;
using Microsoft.Playwright;
using Namotion.Devices.RtspCameras;
using Namotion.Devices.RtspCameras.Tests.Testing;
using Namotion.Interceptor.Testing;

namespace HomeBlaze.E2E.Tests;

/// <summary>
/// E2E tests for the live video of a camera on a tile and in the full screen dialog, against a camera on the loopback
/// interface. With the environment variable <c>CAMERA_SCREENSHOTS</c> naming a folder, they save pictures of both there.
/// </summary>
[Collection(nameof(PlaywrightCollection))]
[Trait("Category", "Integration")]
public class CameraVideoTests : IAsyncLifetime
{
    // A page of the test data that tests may overwrite.
    private const string PageName = "Scratch.md";

    private const string Password = "correct-horse-battery";
    private const string Error = "The camera did not answer. <b>Is it on?</b>";

    private const string ScrollAway = "() => document.getElementById('below').scrollIntoView()";
    private const string ScrollBack = "() => document.querySelector('[data-testid=camera-tile]').scrollIntoView()";

    // A headless browser reports every tab as visible, so the page is told otherwise.
    private const string GoToBackground =
        "() => { Object.defineProperty(document, 'visibilityState', { value: 'hidden', configurable: true }); document.dispatchEvent(new Event('visibilitychange')); }";
    private const string GoToForeground = "() => { delete document.visibilityState; document.dispatchEvent(new Event('visibilitychange')); }";

    private const string LeavePage = "() => Blazor.navigateTo('/pages/Demo/Anchors.md')";
    private const string ReturnToPage = $"() => Blazor.navigateTo('/pages/Demo/{PageName}')";

    // The times are part of the check: a video that only shows a picture now and then has too few different ones.
    private const string CountPictures =
        """
        async video => {
            const canvas = document.createElement('canvas');
            canvas.width = 64;
            canvas.height = 36;
            const context = canvas.getContext('2d', { willReadFrequently: true });
            const pictures = new Set();
            for (let index = 0; index < 8; index++) {
                await new Promise(resolve => setTimeout(resolve, 500));
                context.drawImage(video, 0, 0, canvas.width, canvas.height);
                pictures.add(context.getImageData(0, 0, canvas.width, canvas.height).data.join());
            }

            return pictures.size;
        }
        """;

    private readonly PlaywrightFixture _fixture;
    private readonly TestRtspServer _server = new() { Username = "viewer", Password = Password };
    private StoredSubject<RtspCamera> _camera = null!;

    public CameraVideoTests(PlaywrightFixture fixture)
    {
        _fixture = fixture;
    }

    public async Task InitializeAsync() =>
        _camera = await _fixture.AddStoredSubjectAsync<RtspCamera>(camera =>
        {
            camera.Name = "Driveway";
            camera.StreamUrl = _server.Url.ToString();
            camera.LowResolutionStreamUrl = _server.LowResolutionUrl.ToString();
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
    public async Task WhenScreenHasTheSizeOfADevice_ThenTilesAndDialogFitAndPlay(int width, int height, bool isTouch)
    {
        // Arrange
        var page = await OpenPageAsync(
            $"""
            :: HomeBlaze.Components.GridLayout#cameras Rows=1 Columns=3 CellAspectRatio=1:1
            ::: Cell Row=0 Column=0
            :::: {CreateTile("Mode=Live Fit=Crop")}
            ::: Cell Row=0 Column=1
            :::: {CreateTile("Mode=Live Fit=Whole")}
            ::: Cell Row=0 Column=2
            :::: {CreateTile("Mode=Live Fit=Stretch")}
            ::

            :: {CreateTile("Mode=Live")}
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
            await ExpectLiveAsync(tile);
            await Assertions.Expect(Video(tile)).ToHaveCSSAsync("object-fit", fits[index]);
            var tileBoxes = await PageGeometry.GetBoxesAsync(tile, Video(tile), Badge(tile));
            Assert.Equal(tileBoxes[0], tileBoxes[1]);
            Assert.InRange(tileBoxes[2].Left, tileBoxes[0].Left, tileBoxes[0].Right);
            Assert.InRange(tileBoxes[2].Right, tileBoxes[0].Left, tileBoxes[0].Right);
            Assert.InRange(tileBoxes[2].Bottom, tileBoxes[0].Top, tileBoxes[0].Bottom);
        }

        await tiles.First.EvaluateAsync("tile => tile.scrollIntoView({ block: 'end' })");
        await ExpectLiveAsync(tiles.First);
        await RtspCameraSetupTests.SaveScreenshotAsync(page, $"{width}x{height}-live-tile");
        Assert.DoesNotContain(_server.ReceivedRequests, request => request.Contains(_server.Url.ToString()));

        // Act
        await (isTouch ? TileButton(tiles.First).TapAsync() : TileButton(tiles.First).ClickAsync());

        // Assert
        var dialog = page.GetByTestId("camera-dialog");
        await ExpectLiveAsync(dialog);
        Assert.Contains(_server.ReceivedRequests, request => request.Contains(_server.Url.ToString()));
        await Assertions.Expect(Video(dialog)).ToHaveCSSAsync("object-fit", "contain");
        await page.Locator(".mud-dialog").EvaluateAsync("async dialog => { await Promise.all(dialog.getAnimations().map(animation => animation.finished)); }");
        var boxes = await PageGeometry.GetBoxesAsync(
            Video(dialog), dialog.GetByTestId("camera-dialog-title"), Badge(dialog), dialog.GetByTestId("camera-dialog-close"));
        var (video, title, badge, close) = (boxes[0], boxes[1], boxes[2], boxes[3]);
        Assert.InRange(badge.Left, title.Right, close.Left);
        Assert.Equal(0, video.Left, tolerance: 1);
        Assert.Equal(width, video.Right, tolerance: 1);
        Assert.Equal(close.Bottom, video.Top, tolerance: 1);
        Assert.Equal(height, video.Bottom, tolerance: 1);
        Assert.InRange(await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth"), 0, width);
        await RtspCameraSetupTests.SaveScreenshotAsync(page, $"{width}x{height}-live-dialog");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenVideoIsLive_ThenPictureReallyMoves(bool isInFullScreen)
    {
        // Arrange
        var page = await OpenLiveTileAsync();
        var view = page.GetByTestId("camera-tile");
        if (isInFullScreen)
        {
            await TileButton(view).ClickAsync();
            view = page.GetByTestId("camera-dialog");
        }

        // Act & Assert
        await ExpectLiveAsync(view);
        await ExpectMovingPictureAsync(view);
        await page.WaitForFunctionAsync(
            "video => video.buffered.end(video.buffered.length - 1) - video.currentTime < 1",
            await Video(view).ElementHandleAsync(),
            new() { Timeout = (float)TestTimeouts.Default.TotalMilliseconds });

        // Other browsers start only a muted video without a click.
        await Assertions.Expect(Video(view)).ToHaveJSPropertyAsync("muted", true);
    }

    [Fact]
    public async Task WhenTwoPagesShowTheVideo_ThenTheCameraHasOneConnection()
    {
        // Arrange
        var page = await OpenLiveTileAsync();

        // Act
        var otherPage = await page.Context.NewPageAsync();
        await otherPage.GotoAsync(page.Url);
        await ExpectLiveAsync(otherPage.GetByTestId("camera-tile"));

        // Assert
        await ExpectMovingPictureAsync(page.GetByTestId("camera-tile"));
        Assert.Equal(1, _server.ConnectionCount);
    }

    [Theory]
    [InlineData(ScrollAway, ScrollBack)]
    [InlineData(GoToBackground, GoToForeground)]
    [InlineData(LeavePage, ReturnToPage)]
    public async Task WhenTileIsNotVisible_ThenTheConnectionEndsUntilItIsVisibleAgain(string hide, string show)
    {
        // Arrange
        var page = await OpenLiveTileAsync();

        // Act
        await page.EvaluateAsync(hide);

        // Assert
        await WaitForOpenConnectionsAsync(0);

        // Act
        await page.EvaluateAsync(show);

        // Assert
        await ExpectLiveAsync(page.GetByTestId("camera-tile"));
        await ExpectMovingPictureAsync(page.GetByTestId("camera-tile"));
    }

    [Fact]
    public async Task WhenDialogIsOpen_ThenTheTilePausesAndPlaysAgainAfterwards()
    {
        // Arrange
        var page = await OpenLiveTileAsync();
        var tile = page.GetByTestId("camera-tile");
        var dialog = page.GetByTestId("camera-dialog");

        // Act
        await TileButton(tile).ClickAsync();

        // Assert: the connection of the tile ends, and that of the dialog stays.
        await ExpectLiveAsync(dialog);
        await Assertions.Expect(Video(tile)).Not.ToHaveAttributeAsync("data-playing", "");
        await AsyncTestHelpers.WaitUntilAsync(() => _server.ConnectionCount == 2, message: "The dialog plays the video of the tile");
        await WaitForOpenConnectionsAsync(1);
        await ExpectMovingPictureAsync(dialog);

        // Act
        await dialog.GetByTestId("camera-dialog-close").ClickAsync();

        // Assert
        await ExpectLiveAsync(tile);
    }

    [Fact]
    public async Task WhenDialogOfASnapshotTileCloses_ThenItsConnectionEnds()
    {
        // Arrange
        var page = await OpenPageAsync($":: {CreateTile("Interval=01:00:00")}\n::");
        await RtspCameraSetupTests.ExpectPictureAsync(Picture(page.GetByTestId("camera-tile")));
        await Assertions.Expect(Video(page.GetByTestId("camera-tile"))).ToHaveCountAsync(0);
        await TileButton(page.GetByTestId("camera-tile")).ClickAsync();
        await ExpectLiveAsync(page.GetByTestId("camera-dialog"));

        // Act
        await page.GetByTestId("camera-dialog-close").ClickAsync();

        // Assert
        await WaitForOpenConnectionsAsync(0);
    }

    [Fact]
    public async Task WhenCameraDropsItsConnection_ThenTheVideoComesBack()
    {
        // Arrange
        var page = await OpenLiveTileAsync();
        var connectionCount = _server.ConnectionCount;

        // Act
        _server.DropConnections();

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => _server.ConnectionCount > connectionCount, message: "The camera got no new connection");
        await WaitForMovingPictureAsync(page.GetByTestId("camera-tile"));
        await ExpectLiveAsync(page.GetByTestId("camera-tile"));
    }

    [Fact]
    public async Task WhenCameraGetsAnotherConfiguration_ThenTheVideoComesBack()
    {
        // Arrange
        var page = await OpenLiveTileAsync();
        var connectionCount = _server.ConnectionCount;

        // Act
        await _camera.Subject.ApplyConfigurationAsync(CancellationToken.None);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => _server.ConnectionCount > connectionCount, message: "The camera got no new connection");
        await ExpectLiveAsync(page.GetByTestId("camera-tile"));
        await ExpectMovingPictureAsync(page.GetByTestId("camera-tile"));
    }

    [Fact]
    public async Task WhenPicturesStopWithoutAnEnd_ThenThePlayerConnectsAgain()
    {
        // Arrange: the first connection falls silent, as when a phone changes its network.
        var webSocketCount = 0;
        var isSilent = false;
        var page = await _fixture.CreatePageAsync();
        await RouteVideoAsync(page, (connection, fragment) =>
        {
            Volatile.Write(ref webSocketCount, connection);
            return connection == 1 && Volatile.Read(ref isSilent) ? null : fragment;
        });
        await ShowPageAsync(page, $":: {CreateTile("Mode=Live")}\n::");
        var tile = page.GetByTestId("camera-tile");
        await ExpectLiveAsync(tile);

        // Act
        Volatile.Write(ref isSilent, true);

        // Assert
        await Assertions.Expect(Badge(tile)).ToHaveTextAsync("Connecting");
        await Assertions.Expect(Badge(tile)).ToHaveTextAsync("Retrying");
        await ExpectLiveAsync(tile);
        Assert.Equal(2, Volatile.Read(ref webSocketCount));
        await ExpectMovingPictureAsync(tile);
    }

    [Fact]
    public async Task WhenVideoIsNotThereYet_ThenTheLatestImageShowsWithItsTime()
    {
        // Arrange
        await CaptureImageAsync();
        var page = await _fixture.CreatePageAsync();

        // Act: the server accepts the connection and sends nothing.
        await page.RouteWebSocketAsync("**/camera-streams/**", _ => { });
        await ShowPageAsync(page, $":: {CreateTile("Mode=Live")}\n::");

        // Assert
        var tile = page.GetByTestId("camera-tile");
        await RtspCameraSetupTests.ExpectPictureAsync(Picture(tile));
        await Assertions.Expect(Badge(tile)).ToHaveTextAsync("Connecting");
        await Assertions.Expect(tile.GetByTestId("camera-tile-time")).ToBeVisibleAsync();
        await RtspCameraSetupTests.SaveScreenshotAsync(page, "live-connecting-tile");

        // Act
        await TileButton(tile).ClickAsync();

        // Assert
        var dialog = page.GetByTestId("camera-dialog");
        await RtspCameraSetupTests.ExpectPictureAsync(Picture(dialog));
        await Assertions.Expect(Badge(dialog)).ToHaveTextAsync("Connecting");
        await RtspCameraSetupTests.SaveScreenshotAsync(page, "live-connecting-dialog");
        Assert.Equal(1, _server.ConnectionCount);
    }

    [Fact]
    public async Task WhenServerGivesAReason_ThenItShowsAsTextUntilTheVideoPlays()
    {
        // Arrange
        await CaptureImageAsync();
        var page = await _fixture.CreatePageAsync(new() { ViewportSize = new() { Width = 390, Height = 844 } });
        var isReachable = false;
        await page.RouteWebSocketAsync("**/camera-streams/**", route =>
        {
            if (Volatile.Read(ref isReachable))
            {
                route.ConnectToServer();
            }
            else
            {
                route.Send(Error);
                _ = route.CloseAsync(new() { Code = 1011 });
            }
        });

        // Act
        await ShowPageAsync(page, $":: {CreateTile("Mode=Live")}\n::");

        // Assert
        var tile = page.GetByTestId("camera-tile");
        await Assertions.Expect(Badge(tile)).ToHaveTextAsync("Retrying");
        await Assertions.Expect(tile.GetByTestId("camera-tile-warning")).ToHaveAttributeAsync("aria-label", new Regex($"^{Regex.Escape(Error)} Retrying\\. Time of the picture: "));
        await RtspCameraSetupTests.ExpectPictureAsync(Picture(tile));
        await RtspCameraSetupTests.SaveScreenshotAsync(page, "live-error-tile");

        // Act
        await TileButton(tile).ClickAsync();

        // Assert
        var dialog = page.GetByTestId("camera-dialog");
        await Assertions.Expect(dialog.GetByTestId("camera-dialog-warning")).ToContainTextAsync($"{Error} Retrying. Time of the picture: ");
        await RtspCameraSetupTests.SaveScreenshotAsync(page, "live-error-dialog");

        // Act
        Volatile.Write(ref isReachable, true);

        // Assert
        await ExpectLiveAsync(dialog);
        await Assertions.Expect(dialog.GetByTestId("camera-dialog-warning")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task WhenCameraRefusesTheLogin_ThenItsErrorShows()
    {
        // Arrange
        _camera.Subject.Password = "wrong-password";
        await _camera.Subject.ApplyConfigurationAsync(CancellationToken.None);

        // Act
        var page = await OpenPageAsync($":: {CreateTile("Mode=Live")}\n::");

        // Assert
        var tile = page.GetByTestId("camera-tile");
        await Assertions.Expect(tile.GetByTestId("camera-tile-warning"))
            .ToHaveAttributeAsync("aria-label", $"The camera at {_server.Url.Authority} refused the login. Retrying.");
        await Assertions.Expect(Badge(tile)).ToHaveTextAsync("Retrying");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenBrowserCannotPlayTheVideo_ThenTileAndDialogShowImagesAndANote(bool isRefusedByServer)
    {
        // Arrange
        var page = await _fixture.CreatePageAsync(new() { ViewportSize = new() { Width = 390, Height = 844 } });
        if (isRefusedByServer)
        {
            // As the server does for a video that is not H.264.
            await page.RouteWebSocketAsync("**/camera-streams/**", route => _ = route.CloseAsync(new() { Code = 1003 }));
        }
        else
        {
            await page.AddInitScriptAsync("delete window.MediaSource; delete window.ManagedMediaSource;");
        }

        // Act
        await ShowPageAsync(page, $":: {CreateTile("Mode=Live Interval=00:00:01")}\n::");

        // Assert
        var tile = page.GetByTestId("camera-tile");
        await RtspCameraSetupTests.ExpectPictureAsync(Picture(tile));
        await Assertions.Expect(Badge(tile)).ToHaveTextAsync("No live video");
        await Assertions.Expect(tile.GetByTestId("camera-tile-time")).ToBeVisibleAsync();
        var source = await Picture(tile).GetAttributeAsync("src");
        await Assertions.Expect(Picture(tile)).Not.ToHaveAttributeAsync("src", source!);
        await RtspCameraSetupTests.SaveScreenshotAsync(page, "live-unsupported-tile");

        // Act
        await TileButton(tile).ClickAsync();

        // Assert
        var dialog = page.GetByTestId("camera-dialog");
        await RtspCameraSetupTests.ExpectPictureAsync(Picture(dialog));
        await Assertions.Expect(dialog.GetByTestId("camera-dialog-note")).ToHaveTextAsync("This browser cannot play the live video, so it shows pictures.");
        await RtspCameraSetupTests.SaveScreenshotAsync(page, "live-unsupported-dialog");
        Assert.DoesNotContain(_server.ReceivedRequests, request => request.Contains(_server.LowResolutionUrl.ToString()));
    }

    [Fact]
    public async Task WhenBrowserCannotDecodeTheVideo_ThenTileAndDialogShowImagesAndANote()
    {
        // Arrange: the browser says that it can play the format and then fails, as on a device with a weak decoder.
        var webSocketCount = 0;
        var page = await _fixture.CreatePageAsync();
        await RouteVideoAsync(page, (connection, fragment) =>
        {
            Volatile.Write(ref webSocketCount, connection);
            return Damage(fragment);
        });

        // Act
        await ShowPageAsync(page, $":: {CreateTile("Mode=Live Interval=00:00:01")}\n::");

        // Assert
        var tile = page.GetByTestId("camera-tile");
        await Assertions.Expect(Badge(tile)).ToHaveTextAsync("No live video");
        await RtspCameraSetupTests.ExpectPictureAsync(Picture(tile));
        var webSocketCountAfterMessage = Volatile.Read(ref webSocketCount);

        // More pictures than the time takes in which the player would connect again.
        for (var index = 0; index < 4; index++)
        {
            var source = await Picture(tile).GetAttributeAsync("src");
            await Assertions.Expect(Picture(tile)).Not.ToHaveAttributeAsync("src", source!);
        }

        await Assertions.Expect(Badge(tile)).ToHaveTextAsync("No live video");
        Assert.Equal(webSocketCountAfterMessage, Volatile.Read(ref webSocketCount));

        // Act
        await TileButton(tile).ClickAsync();

        // Assert
        var dialog = page.GetByTestId("camera-dialog");
        await RtspCameraSetupTests.ExpectPictureAsync(Picture(dialog));
        await Assertions.Expect(dialog.GetByTestId("camera-dialog-note")).ToHaveTextAsync("This browser cannot play the live video, so it shows pictures.");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenOneConnectionDeliversDamagedPictures_ThenTheErrorSaysSoAndTheVideoComesBack(bool hasPlayedBefore)
    {
        // Arrange
        var isDamaged = !hasPlayedBefore;
        var page = await _fixture.CreatePageAsync();
        await RouteVideoAsync(page, (connection, fragment) => connection == 1 && Volatile.Read(ref isDamaged) ? Damage(fragment) : fragment);
        await ShowPageAsync(page, $":: {CreateTile("Mode=Live")}\n::");
        var tile = page.GetByTestId("camera-tile");
        if (hasPlayedBefore)
        {
            await ExpectLiveAsync(tile);
        }

        // Act
        Volatile.Write(ref isDamaged, true);

        // Assert
        await Assertions.Expect(tile.GetByTestId("camera-tile-warning"))
            .ToHaveAttributeAsync("aria-label", new Regex("^The browser could not decode the video\\. Retrying\\."));
        await ExpectLiveAsync(tile);
        await ExpectMovingPictureAsync(tile);
    }

    [Fact]
    public async Task WhenPicturesArriveLate_ThenTheVideoSoonCatchesUp()
    {
        // Arrange: 2.5 seconds of pictures that arrive at once, which is too little for a jump.
        const int heldCount = 38;
        var isHolding = false;
        var held = new List<byte[]>();
        var page = await _fixture.CreatePageAsync();
        await RouteVideoAsync(page, (_, fragment) =>
        {
            if (!Volatile.Read(ref isHolding))
            {
                return fragment;
            }

            held.Add(fragment);
            Volatile.Write(ref isHolding, held.Count < heldCount);
            return held.Count < heldCount ? null : [.. held.SelectMany(message => message)];
        });
        await ShowPageAsync(page, $":: {CreateTile("Mode=Live")}\n::");
        var tile = page.GetByTestId("camera-tile");
        await ExpectLiveAsync(tile);

        // Act
        Volatile.Write(ref isHolding, true);

        // Assert: measured in the time of the video, which does not go on while the machine is too busy to play it.
        var caughtUpAfter = await Video(tile).EvaluateAsync<double>(
            """
            video => new Promise(resolve => {
                let start = null;
                const timer = setInterval(() => {
                    const delay = video.buffered.end(video.buffered.length - 1) - video.currentTime;
                    if (delay > 1.5) {
                        start ??= video.currentTime;
                    } else if (start !== null && delay < 1) {
                        clearInterval(timer);
                        resolve(video.currentTime - start);
                    }
                }, 20);
            })
            """);
        Assert.InRange(caughtUpAfter, 0, 8);
    }

    [Fact]
    public async Task WhenBlazorConnectionBreaks_ThenLaterStatesOfTheVideoStillArrive()
    {
        // Arrange
        var isBroken = false;
        var socketCount = 0;
        var lostReport = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var nextReport = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var breakConnection = () => Task.CompletedTask;
        var page = await _fixture.CreatePageAsync();
        await page.RouteWebSocketAsync(new Regex("/_blazor"), route =>
        {
            var isFirst = Interlocked.Increment(ref socketCount) == 1;
            var server = route.ConnectToServer();
            if (isFirst)
            {
                breakConnection = async () =>
                {
                    await server.CloseAsync(new() { Code = 3001 });
                    await route.CloseAsync(new() { Code = 3001 });
                };
            }

            route.OnMessage(frame =>
            {
                var isReport = frame.Binary.AsSpan().IndexOf("Report"u8) >= 0;
                if (isFirst && Volatile.Read(ref isBroken))
                {
                    if (isReport)
                    {
                        lostReport.TrySetResult();
                    }

                    return;
                }

                server.Send(frame.Binary!);
                if (!isFirst && isReport)
                {
                    nextReport.TrySetResult();
                }
            });
            server.OnMessage(frame => route.Send(frame.Binary!));
        });
        await ShowPageAsync(page, $":: {CreateTile("Mode=Live")}\n::");
        var tile = page.GetByTestId("camera-tile");
        await ExpectLiveAsync(tile);

        // Act: a report is lost with the connection, and Blazor then connects again.
        Volatile.Write(ref isBroken, true);
        await page.EvaluateAsync(GoToBackground);
        await lostReport.Task.WaitAsync(TestTimeouts.Default);
        await breakConnection();
        await page.EvaluateAsync(GoToForeground);

        // Assert
        await nextReport.Task.WaitAsync(TestTimeouts.Default);
        await page.EvaluateAsync(GoToBackground);
        await Assertions.Expect(Badge(tile)).ToHaveTextAsync("Connecting");
        await page.EvaluateAsync(GoToForeground);
        await ExpectLiveAsync(tile);
    }

    [Fact]
    public async Task WhenKeyFramesAreRare_ThenOldPicturesAreRemovedAndTheVideoGoesOn()
    {
        // Arrange: each picture shows for 3 seconds, so there are 45 seconds between two key frames. The pictures arrive
        // much faster, so the player jumps after them and the test does not take as long as the video.
        const int pictureSeconds = 3;
        const int keyFrameSeconds = 15 * pictureSeconds;
        var webSocketCount = 0;
        using var stopping = new CancellationTokenSource();
        var page = await _fixture.CreatePageAsync();
        await page.RouteWebSocketAsync("**/camera-streams/**", route =>
        {
            Interlocked.Increment(ref webSocketCount);
            _ = SendPicturesAsync(route);
        });
        await page.AddInitScriptAsync(
            """
            window.emptied = 0;
            window.position = 0;
            setInterval(() => {
                const video = document.querySelector('[data-testid=camera-video]');
                if (video?.dataset.playing === undefined) {
                    return;
                }

                const { buffered, currentTime } = video;
                let isBuffered = false;
                for (let index = 0; index < buffered.length; index++) {
                    isBuffered ||= buffered.start(index) <= currentTime && currentTime <= buffered.end(index);
                }

                window.emptied += isBuffered ? 0 : 1;
                window.position = Math.max(window.position, currentTime);
            }, 20);
            """);

        // Act
        try
        {
            await ShowPageAsync(page, $":: {CreateTile("Mode=Live")}\n::");
            await page.WaitForFunctionAsync($"() => position > {3.5 * keyFrameSeconds}");

            // Assert
            var tile = page.GetByTestId("camera-tile");
            var start = await Video(tile).EvaluateAsync<double>("video => video.buffered.start(0)");
            Assert.InRange(start, keyFrameSeconds, 3 * keyFrameSeconds);
            Assert.Equal(0, start % keyFrameSeconds, tolerance: 0.01);
            Assert.Equal(0, await page.EvaluateAsync<int>("() => emptied"));
            Assert.Equal(1, Volatile.Read(ref webSocketCount));
            await Assertions.Expect(Badge(tile)).ToHaveTextAsync("Live");
        }
        finally
        {
            await stopping.CancelAsync();
        }

        async Task SendPicturesAsync(IWebSocketRoute route)
        {
            var pictures = H264Fixture.LoadPictures("ball-high.h264");
            var parameterSets = pictures[0].Where(unit => (unit[0] & 0x1F) is 7 or 8).Select(unit => (ReadOnlyMemory<byte>)unit).ToList();
            route.Send("video/mp4; codecs=\"avc1.640016\"");
            route.Send(FragmentedMp4.CreateHeader(parameterSets, 640, 360));
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(100));
            const int duration = pictureSeconds * FragmentedMp4.TimeScale;
            for (var index = 0; !stopping.IsCancellationRequested; index++)
            {
                var slices = pictures[index % pictures.Count].Where(unit => (unit[0] & 0x1F) is 1 or 5).Select(unit => (ReadOnlyMemory<byte>)unit).ToList();
                var fragment = new ArrayBufferWriter<byte>();
                FragmentedMp4.WriteFragment(fragment, index + 1, (long)index * duration, duration, slices, isKeyFrame: index % 15 == 0);
                route.Send(fragment.WrittenSpan.ToArray());
                await timer.WaitForNextTickAsync(CancellationToken.None);
            }
        }
    }

    [Fact]
    public async Task WhenCameraIsDeletedWhileItIsWatched_ThenAMessageShowsAndNoFurtherConnectionIsOpened()
    {
        // Arrange
        var page = await OpenPageAsync($":: {CreateTile("Mode=Live")}\n::");
        var webSocketCount = 0;
        page.WebSocket += (_, webSocket) => webSocketCount += webSocket.Url.Contains("/_blazor") ? 0 : 1;
        var tile = page.GetByTestId("camera-tile");
        await ExpectLiveAsync(tile);
        await TileButton(tile).ClickAsync();
        var dialog = page.GetByTestId("camera-dialog");
        await ExpectLiveAsync(dialog);
        var connectionCount = _server.ConnectionCount;

        // Act
        await _camera.DisposeAsync();

        // Assert
        await Assertions.Expect(dialog.GetByTestId("camera-dialog-warning")).ToContainTextAsync("The camera does not exist anymore.");
        await Assertions.Expect(tile.GetByTestId("camera-tile-message")).ToHaveTextAsync($"No camera at the path: /{_camera.Name}");
        await RtspCameraSetupTests.SaveScreenshotAsync(page, "live-deleted-dialog");
        await Assertions.Expect(Badge(dialog)).ToHaveCountAsync(0);

        // A fixed wait, because nothing happens. It is longer than the player waits before it connects again.
        var webSocketCountAfterMessage = webSocketCount;
        await Task.Delay(TimeSpan.FromSeconds(3));
        Assert.Equal(webSocketCountAfterMessage, webSocketCount);
        Assert.Equal(connectionCount, _server.ConnectionCount);
    }

    [Fact]
    public async Task WhenVideoStops_ThenThePageHoldsNothingOfIt()
    {
        // Arrange
        var page = await _fixture.CreatePageAsync();
        await page.AddInitScriptAsync(
            """
            window.held = new Set();
            const { createObjectURL, revokeObjectURL } = URL;
            URL.createObjectURL = object => {
                const url = createObjectURL.call(URL, object);
                if (object instanceof MediaSource) {
                    window.held.add(url);
                }

                return url;
            };
            URL.revokeObjectURL = url => { window.held.delete(url); revokeObjectURL.call(URL, url); };
            const Socket = window.WebSocket;
            window.sockets = [];
            window.WebSocket = class extends Socket {
                constructor(...values) {
                    super(...values);
                    if (this.url.includes('/camera-streams/')) {
                        window.sockets.push(this);
                    }
                }
            };
            """);
        await ShowPageAsync(page, $":: {CreateTile("Mode=Live")}\n::");
        var tile = page.GetByTestId("camera-tile");

        // Act
        await ExpectLiveAsync(tile);
        await page.EvaluateAsync(GoToBackground);
        await page.EvaluateAsync(GoToForeground);
        await ExpectLiveAsync(tile);

        // Assert
        Assert.Equal(1, await page.EvaluateAsync<int>("() => held.size"));

        // Act
        await page.EvaluateAsync(LeavePage);
        await Assertions.Expect(tile).ToHaveCountAsync(0);

        // Assert
        await page.WaitForFunctionAsync("() => held.size === 0 && sockets.length === 2 && sockets.every(socket => socket.readyState === WebSocket.CLOSED)");
    }

    /// <summary>
    /// Passes the video of the server on after <paramref name="change"/>, which gets the number of the connection, from 1 on,
    /// and each message after the format, and returns null for one that is lost.
    /// </summary>
    private static async Task RouteVideoAsync(IPage page, Func<int, byte[], byte[]?> change)
    {
        var connectionCount = 0;
        await page.RouteWebSocketAsync("**/camera-streams/**", route =>
        {
            var connection = Interlocked.Increment(ref connectionCount);
            route.ConnectToServer().OnMessage(frame =>
            {
                // Playwright gives both the text and the bytes of every message.
                if (frame.Text is { } text && text.StartsWith("video/", StringComparison.Ordinal))
                {
                    route.Send(text);
                }
                else if (change(connection, frame.Binary!) is { } message)
                {
                    route.Send(message);
                }
            });
        });
    }

    /// <summary>Overwrites the content of all slices of a fragment, and leaves the header of the video as it is.</summary>
    private static byte[] Damage(byte[] message)
    {
        const int firstUnit = 108; // After the boxes before the pictures
        if (!message.AsSpan(4).StartsWith("moof"u8))
        {
            return message;
        }

        var damaged = message.ToArray();
        var rest = damaged.AsSpan(firstUnit);
        while (!rest.IsEmpty)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(rest);
            rest.Slice(5, length - 1).Fill(0xFF);
            rest = rest[(4 + length)..];
        }

        return damaged;
    }

    private async Task CaptureImageAsync()
    {
        await AsyncTestHelpers.WaitUntilAsync(() => _camera.Subject.Status == ServiceStatus.Running, message: "The camera did not start");
        await _camera.Subject.CaptureImageAsync(CancellationToken.None);
    }

    private string CreateTile(string arguments) => $"HomeBlaze.Cameras.Components.CameraTile Path=\"/{_camera.Name}\" {arguments}";

    private static ILocator Picture(ILocator tileOrDialog) => tileOrDialog.GetByTestId("camera-image");

    private static ILocator Video(ILocator tileOrDialog) => tileOrDialog.GetByTestId("camera-video");

    private static ILocator Badge(ILocator tileOrDialog) => tileOrDialog.GetByTestId("camera-video-badge");

    private static ILocator TileButton(ILocator tile) => tile.GetByTestId("camera-tile-button");

    /// <summary>Opens a page with a live tile and room to scroll it away, and waits until the tile plays.</summary>
    private async Task<IPage> OpenLiveTileAsync()
    {
        var page = await OpenPageAsync($":: {CreateTile("Mode=Live")}\n::\n\n<div style=\"height: 3000px\"></div>\n\n<div id=\"below\">Below</div>");
        await ExpectLiveAsync(page.GetByTestId("camera-tile"));
        return page;
    }

    private async Task<IPage> OpenPageAsync(string content, BrowserNewContextOptions? contextOptions = null)
    {
        // First, because it closes the page of the test before, which would show the new content and ask the new camera too.
        var page = await _fixture.CreatePageAsync(contextOptions);
        await ShowPageAsync(page, content);
        return page;
    }

    private async Task ShowPageAsync(IPage page, string content)
    {
        await _fixture.WriteDemoPageAsync(PageName, $"---\ntitle: Cameras\n---\n\n# Cameras\n\n{content}\n");
        await page.GotoAsync($"{_fixture.ServerAddress}pages/Demo/{PageName}");
        await page.WaitUntilInteractiveAsync();
    }

    private static async Task ExpectLiveAsync(ILocator tileOrDialog)
    {
        await Assertions.Expect(Badge(tileOrDialog)).ToHaveTextAsync("Live");
        await Assertions.Expect(Video(tileOrDialog)).ToHaveAttributeAsync("data-playing", "");
        await Assertions.Expect(Video(tileOrDialog)).ToHaveJSPropertyAsync("videoWidth", 640);
    }

    private static async Task ExpectMovingPictureAsync(ILocator tileOrDialog) =>
        Assert.InRange(await Video(tileOrDialog).EvaluateAsync<int>(CountPictures), 6, 8);

    // For a video that was interrupted: a busy browser needs some seconds to decode what has arrived in the meantime.
    private static async Task WaitForMovingPictureAsync(ILocator tileOrDialog)
    {
        using var timeout = new CancellationTokenSource(TestTimeouts.Default);
        while (await Video(tileOrDialog).EvaluateAsync<int>(CountPictures) < 6)
        {
            Assert.False(timeout.IsCancellationRequested, "The video does not move again.");
        }
    }

    // The camera library closes a connection 10 to 15 seconds after the last viewer left.
    private Task WaitForOpenConnectionsAsync(int count) => AsyncTestHelpers.WaitUntilAsync(
        () => _server.OpenConnectionCount == count, message: $"The camera does not have {count} open connections");
}
