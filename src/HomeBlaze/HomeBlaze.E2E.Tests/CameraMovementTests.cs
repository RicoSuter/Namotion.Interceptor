using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.Cameras.Abstractions;
using HomeBlaze.E2E.Tests.Infrastructure;
using Microsoft.Playwright;
using Namotion.Devices.RtspCameras;
using Namotion.Devices.RtspCameras.Tests.Testing;
using Namotion.Interceptor.Testing;

namespace HomeBlaze.E2E.Tests;

/// <summary>
/// E2E tests for the buttons in the full screen dialog that pan, tilt and zoom a camera, against a camera on the loopback
/// interface. With the environment variable <c>CAMERA_SCREENSHOTS</c> naming a folder, they save pictures of them there.
/// </summary>
[Collection(nameof(PlaywrightCollection))]
[Trait("Category", "Integration")]
public class CameraMovementTests : IAsyncLifetime
{
    // A page of the test data that tests may overwrite.
    private const string PageName = "Scratch.md";

    private const string Username = "viewer";
    private const string Password = "correct-horse-battery";

    private const string Move = "ContinuousMove";
    private const string Stop = "Stop";

    // Nothing happens when the camera is not moved again, so only a fixed wait shows it. It is longer than the time between two
    // moves of a held button.
    private static readonly TimeSpan LongerThanARepetition = TimeSpan.FromSeconds(2);

    private readonly PlaywrightFixture _fixture;
    private readonly TestRtspServer _server = new() { Username = Username, Password = Password };
    private readonly ConcurrentQueue<TimeSpan> _moveTimes = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private TestOnvifServer _onvif = null!;
    private StoredSubject<RtspCamera> _camera = null!;

    // Until it completes, the camera holds back its answer to a move, for a test that made it so.
    private readonly TaskCompletionSource _answerGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile bool _isSlow;

    // What the camera answers to a move in place of the usual answer.
    private volatile TestOnvifServer.Answer? _answer;

    // The calls of the browser that move the camera.
    private int _moveCallCount;

    public CameraMovementTests(PlaywrightFixture fixture)
    {
        _fixture = fixture;
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        _answerGate.TrySetResult(); // The camera answers what it has received before it stops
        await _camera.DisposeAsync();
        await _onvif.DisposeAsync();
        await _server.DisposeAsync();
    }

    [Theory]
    [InlineData(390, 844, true)]
    [InlineData(844, 390, true)]
    [InlineData(820, 1180, true)]
    [InlineData(1180, 820, true)]
    [InlineData(1440, 900, false)]
    public async Task WhenScreenHasTheSizeOfADevice_ThenTheButtonsFitAndMoveTheCamera(int width, int height, bool isTouch)
    {
        // Act
        var dialog = await OpenDialogAsync(
            contextOptions: new() { ViewportSize = new() { Width = width, Height = height }, HasTouch = isTouch, IsMobile = isTouch }, showsButtons: false);

        // Assert
        var page = dialog.Page;
        var buttons = Buttons(dialog);
        await Assertions.Expect(Toggle(dialog)).ToHaveAttributeAsync("aria-pressed", "false");
        var hiddenColor = await GetToggleColorAsync();
        await Assertions.Expect(buttons).ToHaveCountAsync(0);
        await Assertions.Expect(dialog.GetByTestId("camera-video-badge")).ToHaveTextAsync("Live");
        await RtspCameraSetupTests.SaveScreenshotAsync(page, $"{width}x{height}-movement-hidden");

        // Act
        await ShowButtonsAsync(dialog);

        // Assert
        await Assertions.Expect(Toggle(dialog)).ToHaveAttributeAsync("aria-pressed", "true");
        Assert.NotEqual(hiddenColor, await GetToggleColorAsync());
        await Assertions.Expect(buttons).ToHaveCountAsync(6);
        await page.Locator(".mud-dialog").EvaluateAsync("async dialog => { await Promise.all(dialog.getAnimations().map(animation => animation.finished)); }");
        var boxes = await PageGeometry.GetBoxesAsync(
            [.. Enumerable.Range(0, 6).Select(index => buttons.Nth(index)), Toggle(dialog), dialog.GetByTestId("camera-dialog-title"), dialog.GetByTestId("camera-video-badge"), dialog.GetByTestId("camera-dialog-close")]);
        for (var index = 0; index < 7; index++)
        {
            var box = boxes[index];
            Assert.True(box is { Width: >= 44, Height: >= 44 }, $"The button is only {box.Width}x{box.Height} pixels large.");
            Assert.InRange(box.Left, 0, width);
            Assert.InRange(box.Right, 0, width);
            Assert.InRange(box.Bottom, 0, height);
            Assert.All(boxes[(index + 1)..], other => Assert.False(Overlaps(box, other), $"{box} covers {other}."));
        }

        Assert.InRange(await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth"), 0, width);
        Assert.Single(_onvif.ReceivedRequests, request => request.Action == "GetCapabilities");
        Assert.Empty(GetMovements());
        await RtspCameraSetupTests.SaveScreenshotAsync(page, $"{width}x{height}-movement");

        // Act
        await (isTouch ? Button(dialog, "Tilt up").TapAsync() : Button(dialog, "Tilt up").ClickAsync());

        // Assert
        await WaitForStopAsync();
        Assert.Equal([Move, Stop], GetMovements());

        // The mouse is moved away, because the color also differs below it.
        async Task<string> GetToggleColorAsync()
        {
            await page.Mouse.MoveAsync(0, 0);
            return await Toggle(dialog).EvaluateAsync<string>(
                "async toggle => { await Promise.all(toggle.getAnimations().map(animation => animation.finished)); return getComputedStyle(toggle).backgroundColor; }");
        }
    }

    [Theory]
    [InlineData(390, false)]
    [InlineData(390, true)]
    [InlineData(320, false)]
    [InlineData(320, true)]
    public async Task WhenPhoneIsUpright_ThenTheToggleFitsBesideEverythingElseInTheHeader(int width, bool hasWarning)
    {
        // Arrange: without live video, the time shows as well, or the warning in a line of its own.
        var dialog = await OpenDialogAsync(
            contextOptions: new() { ViewportSize = new() { Width = width, Height = 844 }, HasTouch = true, IsMobile = true },
            answerVideo: route =>
            {
                if (hasWarning)
                {
                    _ = route.CloseAsync(new() { Code = 1011, Reason = "The camera did not answer." });
                }
            });

        // Act: a picture that is not of today shows its date too.
        var image = _camera.Subject.LatestImage!;
        _camera.Subject.LatestImage = new Image { Data = image.Data, ContentType = image.ContentType, CapturedAt = DateTimeOffset.UtcNow - TimeSpan.FromDays(7) };

        // Assert
        var badge = dialog.GetByTestId("camera-video-badge");
        var warningOrTime = dialog.GetByTestId(hasWarning ? "camera-dialog-warning" : "camera-dialog-time");
        await Assertions.Expect(badge).ToHaveTextAsync(hasWarning ? "Retrying" : "Connecting");
        await Assertions.Expect(warningOrTime).ToContainTextAsync((DateTime.Now - TimeSpan.FromDays(7)).Year.ToString(CultureInfo.InvariantCulture));
        var close = dialog.GetByTestId("camera-dialog-close");
        var boxes = await PageGeometry.GetBoxesAsync(Toggle(dialog), close, dialog.GetByTestId("camera-dialog-title"), badge, warningOrTime);
        Assert.True(boxes[0] is { Width: >= 44, Height: >= 44 }, $"The toggle is only {boxes[0].Width}x{boxes[0].Height} pixels large.");
        Assert.InRange(boxes[1].Left - boxes[0].Right, 0, 8);
        Assert.Equal(boxes[1].Top, boxes[0].Top);
        Assert.InRange(boxes[2].Width, 100, width);
        Assert.All(boxes[1..], other => Assert.False(Overlaps(boxes[0], other), $"The toggle covers {other}."));
        await RtspCameraSetupTests.SaveScreenshotAsync(dialog.Page, $"{(hasWarning ? "header-warning" : "header-time")}{(width == 390 ? "" : $"-{width}")}");
    }

    [Theory]
    [InlineData(true, false, 4)]
    [InlineData(false, true, 2)]
    public async Task WhenCameraCanDoOnlyAPart_ThenOnlyItsButtonsShow(bool canPanAndTilt, bool canZoom, int count)
    {
        // Act
        var dialog = await OpenDialogAsync(new() { CanPan = canPanAndTilt, CanTilt = canPanAndTilt, CanZoom = canZoom });

        // Assert
        await Assertions.Expect(Buttons(dialog)).ToHaveCountAsync(count);
        await Assertions.Expect(Button(dialog, "Zoom in")).ToHaveCountAsync(canZoom ? 1 : 0);
        await RtspCameraSetupTests.SaveScreenshotAsync(dialog.Page, canZoom ? "zoom-only" : "pan-and-tilt-only");
    }

    [Fact]
    public async Task WhenButtonIsHeld_ThenTheMoveIsRepeatedBeforeTheCameraStopsByItself()
    {
        // Arrange
        var dialog = await OpenDialogAsync();

        // Act
        await HoldWithMouseAsync(Button(dialog, "Pan left"));

        // Assert: any gap can be long on a busy machine, but not all of them.
        await WaitForMovesAsync(5);
        await RtspCameraSetupTests.SaveScreenshotAsync(dialog.Page, "held");
        var times = _moveTimes.ToArray();
        var gaps = times.Zip(times.Skip(1), (time, next) => next - time);
        Assert.InRange(gaps.Min(), TimeSpan.Zero, TimeSpan.FromSeconds(1.8));
        Assert.True(times[4] - times[0] > TimeSpan.FromSeconds(2), "The camera is asked to move more often than needed.");
        Assert.All(_onvif.ReceivedRequests.Where(request => request.Action == Move), request =>
        {
            Assert.Contains("PT2S", request.Text);
            Assert.Contains("x=\"-0.5\" y=\"0\"", request.Text);
        });

        // Act
        await dialog.Page.Mouse.UpAsync();

        // Assert
        await WaitForStopAsync();
        await ExpectNoFurtherMoveAsync();
        Assert.Single(GetMovements(), Stop);
    }

    [Theory]
    [InlineData("the pointer leaves the button")]
    [InlineData("the window loses the focus")]
    [InlineData("the page goes to the background")]
    [InlineData("the buttons are hidden")]
    [InlineData("the main mouse button is released before another one")]
    [InlineData("another page opens")]
    [InlineData("Escape closes the dialog")]
    public async Task WhenButtonIsNotHeldAnymore_ThenTheCameraStops(string reason)
    {
        // Arrange
        var dialog = await OpenDialogAsync();
        var page = dialog.Page;
        var button = Button(dialog, "Pan right");
        if (reason == "the buttons are hidden")
        {
            // Safari gives a clicked button no focus, so it cannot lose it when it is hidden.
            await button.EvaluateAsync("button => button.addEventListener('mousedown', event => event.preventDefault())");
        }

        await HoldWithMouseAsync(button);
        await WaitForMovesAsync(1);

        // Act
        await (reason switch
        {
            "the pointer leaves the button" => page.Mouse.MoveAsync(20, 200),
            "the window loses the focus" => page.EvaluateAsync("() => window.dispatchEvent(new Event('blur'))"),
            "the page goes to the background" => page.EvaluateAsync(
                "() => { Object.defineProperty(document, 'visibilityState', { value: 'hidden', configurable: true }); document.dispatchEvent(new Event('visibilitychange')); }"),
            "the buttons are hidden" => Toggle(dialog).EvaluateAsync("toggle => toggle.click()"), // As by voice, without a pointer
            "the main mouse button is released before another one" => ReleaseMainButtonFirstAsync(),
            "another page opens" => page.EvaluateAsync("() => Blazor.navigateTo('/pages/Demo/Anchors.md')"),
            "Escape closes the dialog" => page.Keyboard.PressAsync("Escape"),
            _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, null)
        });

        // Assert
        await WaitForStopAsync();
        await ExpectNoFurtherMoveAsync();

        async Task ReleaseMainButtonFirstAsync()
        {
            await page.Mouse.DownAsync(new() { Button = MouseButton.Middle });
            await page.Mouse.UpAsync();
        }
    }

    [Theory]
    [InlineData("the finger is lifted")]
    [InlineData("the finger leaves the button")]
    [InlineData("the browser takes the finger")]
    [InlineData("a second finger touches another button")]
    [InlineData("a second finger touches the video")]
    public async Task WhenFingerDoesNotHoldTheButtonAlone_ThenTheCameraStops(string reason)
    {
        // Arrange
        var dialog = await OpenDialogAsync(contextOptions: new() { ViewportSize = new() { Width = 390, Height = 844 }, HasTouch = true, IsMobile = true });
        var debugger = await dialog.Page.Context.NewCDPSessionAsync(dialog.Page);
        var finger = await GetCenterAsync(Button(dialog, "Pan right"));
        var otherButton = await GetCenterAsync(Button(dialog, "Zoom in"));
        await TouchAsync("touchStart", finger);
        await WaitForMovesAsync(1);

        // Act
        await (reason switch
        {
            "the finger is lifted" => TouchAsync("touchEnd"),
            "the finger leaves the button" => TouchAsync("touchMove", (100, 400)),
            "the browser takes the finger" => TouchAsync("touchCancel"),
            "a second finger touches another button" => TouchAsync("touchStart", finger, otherButton),
            "a second finger touches the video" => TouchAsync("touchStart", finger, (100, 400)),
            _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, null)
        });

        // Assert
        await WaitForStopAsync();
        await ExpectNoFurtherMoveAsync();

        Task TouchAsync(string type, params (double X, double Y)[] points) => debugger.SendAsync("Input.dispatchTouchEvent", new()
        {
            ["type"] = type,
            ["touchPoints"] = points.Select((point, index) => new { x = point.X, y = point.Y, id = index }).ToArray()
        });
    }

    [Fact]
    public async Task WhenButtonIsPressedForLong_ThenNoTextIsSelectedAndNoMenuOpens()
    {
        // Arrange
        var dialog = await OpenDialogAsync(contextOptions: new() { ViewportSize = new() { Width = 390, Height = 844 }, HasTouch = true, IsMobile = true });
        var page = dialog.Page;
        var debugger = await page.Context.NewCDPSessionAsync(page);
        var button = Button(dialog, "Tilt down");
        var (x, y) = await GetCenterAsync(button);
        await page.EvaluateAsync(
            """
            () => {
                window.openedMenus = 0;
                window.addEventListener('contextmenu', event => { window.openedMenus += event.defaultPrevented ? 0 : 1; });
                window.preventedTouches = [];
                window.addEventListener('touchstart', event => { window.preventedTouches.push(event.defaultPrevented); });
            }
            """);

        // Act
        await debugger.SendAsync("Input.dispatchTouchEvent", new() { ["type"] = "touchStart", ["touchPoints"] = new[] { new { x, y } } });
        await WaitForMovesAsync(3);
        await button.EvaluateAsync("button => button.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, cancelable: true }))");

        // Assert: still held, so nothing canceled the touch.
        await WaitForMovesAsync(4);
        Assert.DoesNotContain(Stop, GetMovements());
        Assert.Equal(0, await page.EvaluateAsync<int>("() => window.openedMenus"));
        Assert.Equal("", await page.EvaluateAsync<string>("() => getSelection().toString()"));
        Assert.Equal("true", await page.EvaluateAsync<string>("() => window.preventedTouches.join()"));
        await Assertions.Expect(button).ToHaveCSSAsync("user-select", "none");
        await Assertions.Expect(button).ToHaveCSSAsync("touch-action", "none");

        // Act
        await debugger.SendAsync("Input.dispatchTouchEvent", new() { ["type"] = "touchEnd", ["touchPoints"] = Array.Empty<object>() });

        // Assert
        await WaitForStopAsync();

        // Act
        await dialog.GetByTestId("camera-video").TapAsync();

        // Assert: only the buttons take a touch from the browser.
        Assert.Equal("true,false", await page.EvaluateAsync<string>("() => window.preventedTouches.join()"));
    }

    [Theory]
    [InlineData("Space", "release")]
    [InlineData("Enter", "release")]
    [InlineData("Space", "Tab")]
    [InlineData("Space", "toggle")]
    public async Task WhenKeyIsHeld_ThenTheCameraMovesUntilItIsReleasedOrTheButtonLosesTheFocus(string key, string end)
    {
        // Arrange
        var dialog = await OpenDialogAsync();
        var keyboard = dialog.Page.Keyboard;
        await Button(dialog, "Zoom out").FocusAsync();

        // Act
        await keyboard.DownAsync(key);
        await keyboard.DownAsync(key); // As a held key repeats
        await WaitForMovesAsync(2);

        // Assert
        Assert.DoesNotContain(Stop, GetMovements());
        Assert.Contains(_onvif.ReceivedRequests, request => request.Action == Move && request.Text.Contains("<Zoom x=\"-0.5\""));

        // Act
        await (end switch
        {
            "Tab" => keyboard.PressAsync("Tab"),
            "toggle" => Toggle(dialog).ClickAsync(),
            _ => keyboard.UpAsync(key)
        });

        // Assert
        await WaitForStopAsync();
        await ExpectNoFurtherMoveAsync();
    }

    [Fact]
    public async Task WhenToggleIsUsedWithTheKeyboard_ThenItKeepsTheFocusAndTheButtonsFollowIt()
    {
        // Arrange
        var dialog = await OpenDialogAsync(showsButtons: false);
        var keyboard = dialog.Page.Keyboard;

        // Act
        await Toggle(dialog).PressAsync("Space");

        // Assert
        await Assertions.Expect(Buttons(dialog)).ToHaveCountAsync(6);
        await Assertions.Expect(Toggle(dialog)).ToBeFocusedAsync();
        foreach (var name in (string[])["Tilt up", "Pan left", "Pan right", "Tilt down", "Zoom in", "Zoom out"])
        {
            await keyboard.PressAsync("Tab");
            await Assertions.Expect(Button(dialog, name)).ToBeFocusedAsync();
        }

        await keyboard.PressAsync("Tab");
        await Assertions.Expect(dialog.GetByTestId("camera-dialog-close")).ToBeFocusedAsync();
        Assert.Empty(GetMovements());

        // Act
        await Toggle(dialog).PressAsync("Enter");

        // Assert
        await Assertions.Expect(Buttons(dialog)).ToHaveCountAsync(0);
        await Assertions.Expect(Toggle(dialog)).ToBeFocusedAsync();
    }

    [Fact]
    public async Task WhenTheKeyThatMovedTheFocusIsReleasedDuringAPress_ThenThePressGoesOn()
    {
        // Arrange
        var dialog = await OpenDialogAsync();
        var keyboard = dialog.Page.Keyboard;
        await Button(dialog, "Tilt up").FocusAsync();

        // Act
        await keyboard.DownAsync("Tab");
        await keyboard.DownAsync("Space");
        await WaitForMovesAsync(1);
        await keyboard.UpAsync("Tab");

        // Assert
        await WaitForMovesAsync(3);
        Assert.DoesNotContain(Stop, GetMovements());

        // Act
        await keyboard.UpAsync("Space");

        // Assert
        await WaitForStopAsync();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenBrowserIsGoneWhileAButtonIsHeld_ThenTheCameraGetsNoFurtherMove(bool isClosed)
    {
        // Arrange
        var dialog = await OpenDialogAsync();
        var page = dialog.Page;
        await HoldWithMouseAsync(Button(dialog, "Pan right"));
        await WaitForMovesAsync(2);

        // Act
        if (isClosed)
        {
            await page.CloseAsync();
        }
        else
        {
            // The script of the page stands still, as on a suspended phone, and the server does not notice.
            var debugger = await page.Context.NewCDPSessionAsync(page);
            await debugger.SendAsync("Debugger.enable");
            await debugger.SendAsync("Debugger.pause");
        }

        // Assert: every move ends after 2 seconds, so the camera stops when no other one follows. The last one can still be on
        // its way.
        var gone = _clock.Elapsed;
        await Task.Delay(LongerThanARepetition * 2);
        Assert.All(_moveTimes, time => Assert.InRange(time, TimeSpan.Zero, gone + TimeSpan.FromSeconds(1)));
        Assert.All(_onvif.ReceivedRequests.Where(request => request.Action == Move), request => Assert.Contains("PT2S", request.Text));
    }

    [Fact]
    public async Task WhenMoveFails_ThenItsMessageShowsAndItIsNotRepeatedUntilTheButtonIsPressedAgain()
    {
        // Arrange
        var dialog = await OpenDialogAsync(contextOptions: new() { ViewportSize = new() { Width = 390, Height = 844 } });
        var mouse = dialog.Page.Mouse;
        var error = dialog.GetByTestId("camera-movement-error");
        _answer = TestOnvifServer.CreateAnswer("", HttpStatusCode.InternalServerError);

        // Act
        await HoldWithMouseAsync(Button(dialog, "Pan right"));

        // Assert
        await Assertions.Expect(error).ToContainTextAsync($"127.0.0.1:{_onvif.Port}");
        await Assertions.Expect(error).ToBeInViewportAsync(new() { Ratio = 1 });
        await RtspCameraSetupTests.SaveScreenshotAsync(dialog.Page, "movement-error");
        await ExpectNoFurtherMoveAsync();
        Assert.Equal([Move, Stop], GetMovements());

        // Act
        await mouse.UpAsync();
        _answer = null;
        await mouse.DownAsync();

        // Assert
        await WaitForMovesAsync(3);
        await Assertions.Expect(error).ToHaveCountAsync(0);
        Assert.Equal(1, GetMovements().Count(action => action == Stop));

        // Act
        await mouse.UpAsync();

        // Assert
        await WaitForStopAsync();
    }

    [Fact]
    public async Task WhenCameraIsSlow_ThenNoFurtherMoveIsSentBeforeItsAnswerAndTheStopFollows()
    {
        // Arrange
        var dialog = await OpenDialogAsync();
        _isSlow = true;

        // Act
        await HoldWithMouseAsync(Button(dialog, "Pan right"));
        await WaitForMovesAsync(1);
        await Task.Delay(LongerThanARepetition);

        // Assert: counted in the browser, because the server would drop a move that waits when it is told to stop.
        Assert.Equal(1, Volatile.Read(ref _moveCallCount));

        // Act
        await dialog.Page.Mouse.UpAsync();
        await Assertions.Expect(dialog.Locator("[data-held]")).ToHaveCountAsync(0);
        _answerGate.SetResult();

        // Assert
        await WaitForStopAsync();
        Assert.Equal([Move, Stop], GetMovements());
    }

    /// <summary>
    /// Opens the full screen dialog of a camera that can do everything, or what is given, and shows its buttons. The camera
    /// answers the requests for live video, unless the test does.
    /// </summary>
    private async Task<ILocator> OpenDialogAsync(
        CameraMovementCapabilities? capabilities = null, BrowserNewContextOptions? contextOptions = null,
        bool showsButtons = true, Action<IWebSocketRoute>? answerVideo = null)
    {
        _onvif = new TestOnvifServer
        {
            Username = Username,
            Password = Password,
            Profiles = [new("main", "H264", 640, 360, _server.Url.ToString(), capabilities ?? new() { CanPan = true, CanTilt = true, CanZoom = true })],
            AnswerInstead = action => action == Move ? _answer : null,
            AnswersAfter = action =>
            {
                if (action != Move)
                {
                    return Task.CompletedTask;
                }

                _moveTimes.Enqueue(_clock.Elapsed);
                return _isSlow ? _answerGate.Task : Task.CompletedTask;
            }
        };
        _camera = await _fixture.AddStoredSubjectAsync<RtspCamera>(camera =>
        {
            camera.Name = "Driveway";
            camera.StreamUrl = _server.Url.ToString();
            camera.Username = Username;
            camera.Password = Password;
            camera.OnvifPort = _onvif.Port;
        });
        var page = await _fixture.CreatePageAsync(contextOptions);
        page.WebSocket += (_, webSocket) => webSocket.FrameSent += (_, frame) =>
        {
            var text = frame.Text ?? Encoding.UTF8.GetString(frame.Binary ?? []);
            Interlocked.Add(ref _moveCallCount, Regex.Count(text, "MoveAsync"));
        };
        if (answerVideo is not null)
        {
            await page.RouteWebSocketAsync("**/camera-streams/**", answerVideo);
        }

        await _fixture.WriteDemoPageAsync(
            PageName, $"---\ntitle: Cameras\n---\n\n:: HomeBlaze.Cameras.Components.CameraTile Path=\"/{_camera.Name}\" Interval=01:00:00\n::\n");
        await page.GotoAsync($"{_fixture.ServerAddress}pages/Demo/{PageName}");
        await page.WaitUntilInteractiveAsync();
        await RtspCameraSetupTests.ExpectPictureAsync(page.GetByTestId("camera-tile").GetByTestId("camera-image"));
        await page.GetByTestId("camera-tile-button").ClickAsync();
        var dialog = page.GetByTestId("camera-dialog");
        await Assertions.Expect(Toggle(dialog)).ToBeVisibleAsync();
        if (showsButtons)
        {
            await ShowButtonsAsync(dialog);
        }

        return dialog;
    }

    private static async Task ShowButtonsAsync(ILocator dialog)
    {
        await Toggle(dialog).ClickAsync();
        await Assertions.Expect(Buttons(dialog).First).ToBeVisibleAsync();
    }

    private static ILocator Toggle(ILocator dialog) => dialog.GetByTestId("camera-movement-toggle");

    private static ILocator Buttons(ILocator dialog) => dialog.GetByTestId("camera-movement").GetByRole(AriaRole.Button);

    private static ILocator Button(ILocator dialog, string name) => Buttons(dialog).And(dialog.Page.GetByLabel(name, new() { Exact = true }));

    private static async Task HoldWithMouseAsync(ILocator button)
    {
        await button.HoverAsync();
        await button.Page.Mouse.DownAsync();
    }

    private static async Task<(double X, double Y)> GetCenterAsync(ILocator button)
    {
        await button.HoverAsync(); // Waits until the button does not move anymore
        var box = await PageGeometry.GetBoxAsync(button);
        return ((box.Left + box.Right) / 2, (box.Top + box.Bottom) / 2);
    }

    private static bool Overlaps(Box box, Box other) =>
        box.Left < other.Right && other.Left < box.Right && box.Top < other.Bottom && other.Top < box.Bottom;

    private string[] GetMovements() =>
        [.. _onvif.ReceivedRequests.Select(request => request.Action).Where(action => action is Move or Stop)];

    private Task WaitForMovesAsync(int count) => AsyncTestHelpers.WaitUntilAsync(
        () => _moveTimes.Count >= count, message: $"The camera did not get {count} moves");

    private Task WaitForStopAsync() => AsyncTestHelpers.WaitUntilAsync(
        () => GetMovements().LastOrDefault() == Stop, message: "The camera was not stopped");

    private async Task ExpectNoFurtherMoveAsync()
    {
        var count = _moveTimes.Count;
        await Task.Delay(LongerThanARepetition);
        Assert.Equal(count, _moveTimes.Count);
    }
}
