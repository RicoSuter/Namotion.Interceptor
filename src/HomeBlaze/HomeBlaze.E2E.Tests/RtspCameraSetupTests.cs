using HomeBlaze.Cameras.Abstractions.Video;
using HomeBlaze.E2E.Tests.Infrastructure;
using Microsoft.Playwright;
using Namotion.Devices.RtspCameras;
using Namotion.Devices.RtspCameras.Tests.Testing;
using Namotion.Interceptor.Testing;

namespace HomeBlaze.E2E.Tests;

/// <summary>
/// E2E tests for the form that creates and edits an RTSP camera, against a camera on the loopback interface. With the
/// environment variable <c>CAMERA_SCREENSHOTS</c> naming a folder, they save pictures of the dialog there.
/// </summary>
[Collection(nameof(PlaywrightCollection))]
[Trait("Category", "Integration")]
public class RtspCameraSetupTests
{
    private const string Username = "viewer";
    private const string Password = "correct-horse-battery";

    private readonly PlaywrightFixture _fixture;

    public RtspCameraSetupTests(PlaywrightFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task WhenCameraIsTestedAndCreated_ThenPictureShowsAndCameraCapturesImages()
    {
        // Arrange
        await using var server = CreateServer();
        var name = $"Camera{Guid.NewGuid():N}";
        var page = await _fixture.CreatePageAsync();
        try
        {
            var dialog = await OpenCreateDialogAsync(page, name);
            await dialog.GetByLabel("Name", new() { Exact = true }).FillAsync("Driveway");
            await FillConnectionAsync(dialog, server, Password);

            // Act
            await TestButton(dialog).ClickAsync();

            // Assert
            await ExpectPictureAsync(dialog.GetByTestId("camera-test-picture"));

            // Act
            await SubjectSetupDialogTests.CreateAsync(page);

            // Assert
            var file = await _fixture.WaitForFileTextAsync(
                _fixture.GetPagePath($"{name}.json"), text => text.Contains("Driveway"), "The camera was not stored");
            Assert.Contains($"\"streamUrl\": \"{server.Url}\"", file);
            Assert.DoesNotContain(Password, file);

            var browser = await SubjectBrowserPage.OpenAsync(_fixture, name);
            await browser.GetByRole(AriaRole.Button, new() { Name = "Capture image" }).ClickAsync();
            await ExpectPictureAsync(browser.GetByRole(AriaRole.Dialog).GetByRole(AriaRole.Img, new() { Name = "Capture image" }));
        }
        finally
        {
            await _fixture.DeleteStoredSubjectByNameAsync(name);
        }
    }

    [Fact]
    public async Task WhenPasswordIsWrong_ThenTestShowsTheErrorUntilTheNextEdit()
    {
        // Arrange
        await using var server = CreateServer();
        var page = await _fixture.CreatePageAsync();
        var dialog = await OpenCreateDialogAsync(page, "WrongPassword");
        await FillConnectionAsync(dialog, server, "wrong-password");

        // A screen reader announces only what appears in a region that is already there.
        var announced = dialog.Locator("[aria-live='polite']");
        await Assertions.Expect(announced).ToHaveCountAsync(1);

        // Act
        await TestButton(dialog).ClickAsync();

        // Assert
        var error = announced.GetByTestId("camera-test-error");
        await Assertions.Expect(error).ToHaveTextAsync($"The camera at 127.0.0.1:{server.Url.Port} refused the login.");
        await Assertions.Expect(SubjectSetupDialogTests.CreateButton(page)).ToBeEnabledAsync();
        await SaveScreenshotAsync(page, "error");

        // Act
        await dialog.GetByLabel("Password", new() { Exact = true }).FillAsync(Password);

        // Assert
        await Assertions.Expect(error).ToHaveCountAsync(0);
        await TestButton(dialog).ClickAsync();
        await ExpectPictureAsync(dialog.GetByTestId("camera-test-picture"));
    }

    [Theory]
    [InlineData("Stream address")]
    [InlineData("Low resolution stream address (optional)")]
    public async Task WhenAddressContainsALogin_ThenItsFieldShowsTheErrorAndNothingCanBeTestedOrCreated(string label)
    {
        // Arrange
        var page = await _fixture.CreatePageAsync();
        var dialog = await OpenCreateDialogAsync(page, "AddressWithLogin");
        await dialog.GetByLabel("Stream address", new() { Exact = true }).FillAsync("rtsp://192.168.1.123:554/stream1");
        await Assertions.Expect(TestButton(dialog)).ToBeEnabledAsync();
        var address = dialog.GetByLabel(label, new() { Exact = true });

        // Act
        await address.FillAsync("rtsp://viewer:secret@192.168.1.123:554/stream1");

        // Assert
        await Assertions.Expect(GetField(address)).ToContainTextAsync("Enter the username and password in their own fields, not in the address.");
        await Assertions.Expect(TestButton(dialog)).ToBeDisabledAsync();
        await Assertions.Expect(SubjectSetupDialogTests.CreateButton(page)).ToBeDisabledAsync();
    }

    [Fact]
    public async Task WhenFormIsEditedDuringATest_ThenTheTestIsCanceled()
    {
        // Arrange
        await using var server = new TestRtspServer { AnswerInstead = _ => [] };
        var page = await _fixture.CreatePageAsync();
        var dialog = await OpenCreateDialogAsync(page, "EditedDuringTest");
        await StartTestWithoutAnswerAsync(dialog, server);

        // Act
        await dialog.GetByLabel("Name", new() { Exact = true }).FillAsync("Driveway");

        // Assert
        await Assertions.Expect(dialog.GetByRole(AriaRole.Progressbar)).ToHaveCountAsync(0);
        await WaitForCanceledTestAsync(server);
    }

    [Fact]
    public async Task WhenDialogIsClosedDuringATest_ThenTheTestIsCanceled()
    {
        // Arrange
        await using var server = new TestRtspServer { AnswerInstead = _ => [] };
        var page = await _fixture.CreatePageAsync();
        var dialog = await OpenCreateDialogAsync(page, "ClosedDuringTest");
        await StartTestWithoutAnswerAsync(dialog, server);

        // Act
        await page.GetByTestId("cancel-button").ClickAsync();

        // Assert
        await WaitForCanceledTestAsync(server);
    }

    [Fact]
    public async Task WhenTestIsStartedWithTheKeyboard_ThenItsButtonKeepsTheFocus()
    {
        // Arrange
        await using var server = CreateServer();
        var page = await _fixture.CreatePageAsync();
        var dialog = await OpenCreateDialogAsync(page, "Keyboard");
        await FillConnectionAsync(dialog, server, Password);

        // Act
        await TestButton(dialog).PressAsync("Enter");

        // Assert
        await ExpectPictureAsync(dialog.GetByTestId("camera-test-picture"));
        await Assertions.Expect(TestButton(dialog)).ToBeFocusedAsync();
    }

    [Fact]
    public async Task WhenCameraIsEditedWithAnEmptyPassword_ThenTheStoredOneIsTestedAndKept()
    {
        // Arrange
        await using var server = CreateServer();
        await using var stored = await _fixture.AddStoredSubjectAsync<RtspCamera>(camera =>
        {
            camera.StreamUrl = server.Url.ToString();
            camera.LowResolutionStreamUrl = server.LowResolutionUrl.ToString();
            camera.ImageResolution = VideoResolution.Low;
            camera.Username = Username;
            camera.Password = Password;
        });
        var (page, dialog) = await OpenEditDialogAsync(stored.Name);
        await Assertions.Expect(dialog.GetByLabel("Password", new() { Exact = true })).ToHaveValueAsync("");
        await dialog.GetByLabel("Name", new() { Exact = true }).FillAsync("Driveway");

        // Act
        await TestButton(dialog).ClickAsync();

        // Assert
        await ExpectPictureAsync(dialog.GetByTestId("camera-test-picture"));
        Assert.Null(stored.Subject.LatestImage);
        Assert.All(server.ReceivedRequests.Where(request => request.StartsWith("DESCRIBE")), request => Assert.Equal($"DESCRIBE {server.LowResolutionUrl}", request));
        await SaveScreenshotAsync(page, "edit");

        // Act
        await SaveAsync(dialog);

        // Assert
        Assert.Equal("Driveway", stored.Subject.Name);
        Assert.Equal(Password, stored.Subject.Password);
        Assert.NotNull(await stored.Subject.CaptureImageAsync(CancellationToken.None));
    }

    [Theory]
    [InlineData("Stream address")]
    [InlineData("Low resolution stream address (optional)")]
    public async Task WhenAddressIsChangedToAnotherHost_ThenThePasswordHasToBeEnteredAgain(string label)
    {
        // Arrange
        await using var stored = await _fixture.AddStoredSubjectAsync<RtspCamera>(camera =>
        {
            camera.StreamUrl = "rtsp://192.168.1.123:554/stream1";
            camera.Username = Username;
            camera.Password = Password;
        });
        var (_, dialog) = await OpenEditDialogAsync(stored.Name);
        var address = dialog.GetByLabel(label, new() { Exact = true });
        var password = dialog.GetByLabel("Password", new() { Exact = true });
        await address.FillAsync("rtsp://192.168.1.123:8554/stream2");
        await Assertions.Expect(SaveButton(dialog)).ToBeEnabledAsync();

        // Act
        await address.FillAsync("rtsp://192.168.1.124:554/stream1");

        // Assert
        await Assertions.Expect(GetField(password)).ToContainTextAsync("The camera has another address. Enter its password again.");
        await Assertions.Expect(TestButton(dialog)).ToBeDisabledAsync();
        await Assertions.Expect(SaveButton(dialog)).ToBeDisabledAsync();

        // Act
        await password.FillAsync("another-password");
        await SaveAsync(dialog);

        // Assert
        Assert.Contains("rtsp://192.168.1.124:554/stream1", new[] { stored.Subject.StreamUrl, stored.Subject.LowResolutionStreamUrl });
        Assert.Equal("another-password", stored.Subject.Password);
    }

    [Fact]
    public async Task WhenAddressIsChangedToAnotherHostWithoutALogin_ThenTheStoredPasswordIsRemoved()
    {
        // Arrange
        await using var stored = await _fixture.AddStoredSubjectAsync<RtspCamera>(camera =>
        {
            camera.StreamUrl = "rtsp://192.168.1.123:554/stream1";
            camera.Username = Username;
            camera.Password = Password;
        });
        var (_, dialog) = await OpenEditDialogAsync(stored.Name);

        // Act
        await dialog.GetByLabel("Stream address", new() { Exact = true }).FillAsync("rtsp://192.168.1.124:554/stream1");
        await dialog.GetByLabel("Username", new() { Exact = true }).FillAsync("");
        await SaveAsync(dialog);

        // Assert
        Assert.Equal("rtsp://192.168.1.124:554/stream1", stored.Subject.StreamUrl);
        Assert.Null(stored.Subject.Password);
    }

    [Fact]
    public async Task WhenBasicAndLowResolutionAreChosen_ThenTheyAreTestedAndSaved()
    {
        // Arrange
        await using var server = CreateServer();
        server.Challenges = [TestRtspServer.BasicChallenge];
        await using var stored = await _fixture.AddStoredSubjectAsync<RtspCamera>(camera =>
        {
            camera.StreamUrl = server.Url.ToString();
            camera.Username = Username;
            camera.Password = Password;
        });
        var (page, dialog) = await OpenEditDialogAsync(stored.Name);
        await dialog.GetByLabel("Low resolution stream address (optional)", new() { Exact = true }).FillAsync(server.LowResolutionUrl.ToString());
        await SelectAsync(page, "Authentication", "Basic");
        await SelectAsync(page, "Image resolution", "Low");
        await dialog.GetByLabel("Keep live video open (seconds)").FillAsync("30");

        // Act
        await TestButton(dialog).ClickAsync();
        await ExpectPictureAsync(dialog.GetByTestId("camera-test-picture"));
        await SaveAsync(dialog);

        // Assert
        Assert.Equal(server.LowResolutionUrl.ToString(), stored.Subject.LowResolutionStreamUrl);
        Assert.Equal(RtspAuthentication.Basic, stored.Subject.Authentication);
        Assert.Equal(VideoResolution.Low, stored.Subject.ImageResolution);
        Assert.Equal(TimeSpan.FromSeconds(30), stored.Subject.StreamIdleTimeout);
    }

    [Fact]
    public async Task WhenTheTimeForLiveVideoIsEmptied_ThenItsFieldShowsTheErrorAndNothingCanBeSaved()
    {
        // Arrange
        await using var stored = await _fixture.AddStoredSubjectAsync<RtspCamera>(camera => camera.StreamUrl = "rtsp://192.168.1.123:554/stream1");
        var (_, dialog) = await OpenEditDialogAsync(stored.Name);
        var seconds = dialog.GetByLabel("Keep live video open (seconds)");
        await Assertions.Expect(seconds).ToHaveValueAsync("10");
        await seconds.FillAsync("20");
        await Assertions.Expect(SaveButton(dialog)).ToBeEnabledAsync();

        // Act
        await seconds.FillAsync("");

        // Assert
        await Assertions.Expect(GetField(seconds)).ToContainTextAsync("Enter how many seconds, or 0 to close it at once.");
        await Assertions.Expect(SaveButton(dialog)).ToBeDisabledAsync();
        Assert.Equal(TimeSpan.FromSeconds(10), stored.Subject.StreamIdleTimeout);
    }

    [Fact]
    public async Task WhenCameraChangesWhileItIsEdited_ThenOnlyTheEditedValueIsWritten()
    {
        // Arrange
        await using var stored = await _fixture.AddStoredSubjectAsync<RtspCamera>(camera =>
        {
            camera.StreamUrl = "rtsp://192.168.1.123:554/stream1";
            camera.Username = Username;
        });
        var (_, dialog) = await OpenEditDialogAsync(stored.Name);
        stored.Subject.Username = "changed-elsewhere";

        // Act
        await dialog.GetByLabel("Name", new() { Exact = true }).FillAsync(" Driveway ");
        await SaveAsync(dialog);

        // Assert
        Assert.Equal("Driveway", stored.Subject.Name);
        Assert.Equal("changed-elsewhere", stored.Subject.Username);
    }

    [Fact]
    public async Task WhenCameraGetsAnotherHostWhileItIsEdited_ThenItsNewPasswordIsNotUsedForTheOldHost()
    {
        // Arrange
        await using var stored = await _fixture.AddStoredSubjectAsync<RtspCamera>(camera =>
        {
            camera.StreamUrl = "rtsp://192.168.1.123:554/stream1";
            camera.Username = Username;
            camera.Password = Password;
        });
        var (_, dialog) = await OpenEditDialogAsync(stored.Name);
        stored.Subject.StreamUrl = "rtsp://192.168.1.124:554/stream1";
        stored.Subject.Password = "another-password";

        // Act
        await dialog.GetByLabel("Stream address", new() { Exact = true }).FillAsync("rtsp://192.168.1.123:554/stream2");

        // Assert
        await Assertions.Expect(GetField(dialog.GetByLabel("Password", new() { Exact = true }))).ToContainTextAsync("Enter its password again.");
        await Assertions.Expect(TestButton(dialog)).ToBeDisabledAsync();
    }

    [Theory]
    [InlineData(390, 844)]
    [InlineData(820, 1180)]
    [InlineData(1440, 900)]
    public async Task WhenScreenHasTheSizeOfADevice_ThenTheDialogFitsWithoutHorizontalScrolling(int width, int height)
    {
        // Arrange
        await using var server = CreateServer();
        var page = await _fixture.CreatePageAsync();
        var dialog = await OpenCreateDialogAsync(page, "Driveway");
        await FillConnectionAsync(dialog, server, Password);

        // Act
        await page.SetViewportSizeAsync(width, height);

        // Assert
        await ExpectToFitAsync();
        await SaveScreenshotAsync(page, $"{width}x{height}-form");

        // Act
        await TestButton(dialog).ClickAsync();

        // Assert
        var picture = dialog.GetByTestId("camera-test-picture");
        await ExpectPictureAsync(picture);
        await Assertions.Expect(picture).ToBeInViewportAsync(new() { Ratio = 1 });
        await ExpectToFitAsync();
        await SaveScreenshotAsync(page, $"{width}x{height}-picture");

        async Task ExpectToFitAsync()
        {
            var overflow = await page.Locator(".mud-dialog .mud-dialog-content")
                .EvaluateAsync<int>("element => element.scrollWidth - element.clientWidth");
            Assert.Equal(0, overflow);

            var frame = await PageGeometry.GetBoxAsync(page.Locator(".mud-dialog"));
            Assert.InRange(frame.Left, 0, width);
            Assert.InRange(frame.Right, 0, width);
            foreach (var button in await page.Locator(".mud-dialog").GetByRole(AriaRole.Button).AllAsync())
            {
                var box = await PageGeometry.GetBoxAsync(button);
                Assert.True(box.Left >= frame.Left && box.Right <= frame.Right, $"The button '{await button.InnerTextAsync()}' sticks out of the dialog.");
            }
        }
    }

    private static TestRtspServer CreateServer() => new() { Username = Username, Password = Password };

    /// <summary>The field of an input with its label, help and error.</summary>
    private static ILocator GetField(ILocator input) =>
        input.Locator("xpath=ancestor::div[contains(concat(' ', normalize-space(@class), ' '), ' mud-input-control ')][1]");

    private static ILocator SaveButton(ILocator dialog) => dialog.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true });

    private static ILocator TestButton(ILocator dialog) => dialog.GetByRole(AriaRole.Button, new() { Name = "Test", Exact = true });

    private async Task<ILocator> OpenCreateDialogAsync(IPage page, string name)
    {
        await SubjectSetupDialogTests.OpenDialogAsync(_fixture, page);
        await Assertions.Expect(page.GetByTestId("type-group-cameras")).ToBeVisibleAsync();
        await SubjectSetupDialogTests.PickTypeAsync(page, "rtspcamera");
        await Assertions.Expect(SubjectSetupDialogTests.DialogTitle(page)).ToHaveTextAsync("Create RTSP camera");
        await page.GetByTestId("create-name-input").FillAsync(name);
        return SubjectSetupDialogTests.Dialog(page);
    }

    private async Task<(IPage Page, ILocator Dialog)> OpenEditDialogAsync(string name)
    {
        var page = await SubjectBrowserPage.OpenAsync(_fixture, name);
        await page.Locator("#scrollContainer [data-testid='subject-pane']").Last.GetByTestId("edit-subject-button").ClickAsync();
        var dialog = page.GetByRole(AriaRole.Dialog);
        await dialog.WaitForDialogFocusAsync();
        return (page, dialog);
    }

    private static async Task SelectAsync(IPage page, string label, string option)
    {
        await page.GetByRole(AriaRole.Dialog).GetByLabel(label, new() { Exact = true }).ClickAsync();
        var item = page.GetByRole(AriaRole.Option, new() { Name = option, Exact = true });
        await item.ClickAsync();

        // Until the list is closed, the next field can get its old value back while it is filled.
        await Assertions.Expect(item).ToHaveCountAsync(0);
    }

    private static async Task SaveAsync(ILocator editDialog)
    {
        await SaveButton(editDialog).ClickAsync();
        await Assertions.Expect(editDialog).ToHaveCountAsync(0);
    }

    private static async Task StartTestWithoutAnswerAsync(ILocator dialog, TestRtspServer server)
    {
        await FillConnectionAsync(dialog, server, Password);
        await TestButton(dialog).ClickAsync();
        await Assertions.Expect(dialog.GetByRole(AriaRole.Progressbar)).ToBeVisibleAsync();
        await AsyncTestHelpers.WaitUntilAsync(() => server.ConnectionCount == 1, message: "The test did not connect to the camera");
    }

    // The camera library gives up on its own after 10 seconds without an answer, so a longer wait would also pass for a
    // test that is still running.
    private static Task WaitForCanceledTestAsync(TestRtspServer server) =>
        AsyncTestHelpers.WaitUntilAsync(() => server.OpenConnectionCount == 0, TimeSpan.FromSeconds(5), message: "The test was not canceled");

    private static async Task FillConnectionAsync(ILocator dialog, TestRtspServer server, string password)
    {
        await dialog.GetByLabel("Stream address", new() { Exact = true }).FillAsync(server.Url.ToString());
        await dialog.GetByLabel("Username", new() { Exact = true }).FillAsync(Username);
        await dialog.GetByLabel("Password", new() { Exact = true }).FillAsync(password);
    }

    internal static async Task ExpectPictureAsync(ILocator picture)
    {
        await Assertions.Expect(picture).ToBeVisibleAsync();
        await Assertions.Expect(picture).ToHaveJSPropertyAsync("naturalWidth", 640);
    }

    internal static async Task SaveScreenshotAsync(IPage page, string name)
    {
        if (Environment.GetEnvironmentVariable("CAMERA_SCREENSHOTS") is { Length: > 0 } folder)
        {
            await page.ScreenshotAsync(new() { Path = Path.Combine(folder, $"{name}.png"), Animations = ScreenshotAnimations.Disabled });
        }
    }
}
