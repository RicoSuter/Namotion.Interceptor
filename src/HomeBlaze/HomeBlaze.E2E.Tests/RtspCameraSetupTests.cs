using System.Net;
using HomeBlaze.Abstractions.Discovery;
using HomeBlaze.Cameras.Abstractions.Video;
using HomeBlaze.E2E.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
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
        var announced = dialog.Locator("[aria-live='polite'][data-testid='camera-test-status']");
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
        await ExpectToFitAsync(page, width);
        await SaveScreenshotAsync(page, $"{width}x{height}-form");

        // Act
        await TestButton(dialog).ClickAsync();

        // Assert
        var picture = dialog.GetByTestId("camera-test-picture");
        await ExpectPictureAsync(picture);
        await Assertions.Expect(picture).ToBeInViewportAsync(new() { Ratio = 1 });
        await ExpectToFitAsync(page, width);
        await SaveScreenshotAsync(page, $"{width}x{height}-picture");
    }

    [Fact]
    public async Task WhenDiscoveredCameraIsPicked_ThenItsAddressesAreReadTestedAndCreated()
    {
        // Arrange
        await using var server = CreateServer();
        await using var onvif = CreateOnvifServer(server);
        var name = $"Camera{Guid.NewGuid():N}";
        var page = await _fixture.CreatePageAsync();
        try
        {
            // Act
            var dialog = await PickDiscoveredCameraAsync(page, onvif);

            // Assert
            await Assertions.Expect(dialog.GetByTestId("camera-discovered")).ToContainTextAsync("Found Driveway at 127.0.0.1.");
            await Assertions.Expect(dialog.GetByLabel("Name", new() { Exact = true })).ToHaveValueAsync("Driveway");
            await Assertions.Expect(dialog.GetByLabel("ONVIF port (optional)", new() { Exact = true })).ToHaveValueAsync($"{onvif.Port}");
            await Assertions.Expect(StreamAddressField(dialog)).ToHaveValueAsync("");
            await Assertions.Expect(TestButton(dialog)).ToBeDisabledAsync();
            Assert.Empty(onvif.ReceivedRequests);

            // Act
            await page.GetByTestId("create-name-input").FillAsync(name);
            await FillLoginAsync(dialog, Password);
            await ReadButton(dialog).ClickAsync();

            // Assert
            await Assertions.Expect(StreamAddressField(dialog)).ToHaveValueAsync(server.Url.AbsoluteUri);
            await Assertions.Expect(LowResolutionStreamAddressField(dialog)).ToHaveValueAsync(server.LowResolutionUrl.AbsoluteUri);
            await Assertions.Expect(dialog.GetByTestId("camera-addresses-read")).ToBeVisibleAsync();
            Assert.False(File.Exists(_fixture.GetPagePath($"{name}.json")));

            // Act
            await TestButton(dialog).ClickAsync();
            await ExpectPictureAsync(dialog.GetByTestId("camera-test-picture"));
            await SubjectSetupDialogTests.CreateButton(page).ClickAsync();

            // Assert
            var file = await _fixture.WaitForFileTextAsync(
                _fixture.GetPagePath($"{name}.json"), text => text.Contains("Driveway"), "The camera was not stored");
            Assert.Contains($"\"streamUrl\": \"{server.Url}\"", file);
            Assert.Contains($"\"onvifPort\": {onvif.Port}", file);
            await Assertions.Expect(dialog.GetByTestId("discovery-row-existing").Filter(new() { HasText = "127.0.0.1" })).ToBeVisibleAsync();
        }
        finally
        {
            await _fixture.DeleteStoredSubjectByNameAsync(name);
        }
    }

    [Fact]
    public async Task WhenAddressesCannotBeRead_ThenTheMessageSaysWhyAndTheTypedValuesStay()
    {
        // Arrange
        await using var server = CreateServer();
        await using var onvif = CreateOnvifServer(server);
        var page = await _fixture.CreatePageAsync();
        var dialog = await OpenCreateDialogAsync(page, "WrongLogin");
        await dialog.GetByLabel("Name", new() { Exact = true }).FillAsync("Driveway");
        await StreamAddressField(dialog).FillAsync("rtsp://127.0.0.1/typed");
        await LowResolutionStreamAddressField(dialog).FillAsync("rtsp://127.0.0.1/typed-low");
        await FillLoginAsync(dialog, "wrong-password");
        await Assertions.Expect(ReadButton(dialog)).ToBeDisabledAsync();
        await dialog.GetByLabel("ONVIF port (optional)", new() { Exact = true }).FillAsync($"{onvif.Port}");
        await Assertions.Expect(ReadButton(dialog)).ToBeEnabledAsync();

        // Act
        await ReadButton(dialog).PressAsync("Enter");

        // Assert
        var error = dialog.GetByTestId("camera-read-error");
        await Assertions.Expect(error).ToHaveTextAsync($"The camera at 127.0.0.1:{onvif.Port} refused the login. You can also enter the addresses by hand.");
        await Assertions.Expect(ReadButton(dialog)).ToBeFocusedAsync();
        await Assertions.Expect(dialog.GetByLabel("Name", new() { Exact = true })).ToHaveValueAsync("Driveway");
        await Assertions.Expect(StreamAddressField(dialog)).ToHaveValueAsync("rtsp://127.0.0.1/typed");
        await Assertions.Expect(LowResolutionStreamAddressField(dialog)).ToHaveValueAsync("rtsp://127.0.0.1/typed-low");
        await Assertions.Expect(dialog.GetByLabel("Username", new() { Exact = true })).ToHaveValueAsync(Username);
        await Assertions.Expect(dialog.GetByLabel("Password", new() { Exact = true })).ToHaveValueAsync("wrong-password");
        await Assertions.Expect(SubjectSetupDialogTests.CreateButton(page)).ToBeEnabledAsync();
        await SaveScreenshotAsync(page, "read-error");

        // Act
        await dialog.GetByLabel("Password", new() { Exact = true }).FillAsync(Password);

        // Assert
        await Assertions.Expect(error).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task WhenAddressIsChangedToAnotherHost_ThenItsAddressesAreOnlyReadWithAnEnteredPassword()
    {
        // Arrange
        await using var server = CreateServer();
        await using var onvif = CreateOnvifServer(server);
        await using var stored = await _fixture.AddStoredSubjectAsync<RtspCamera>(camera =>
        {
            camera.StreamUrl = "rtsp://192.168.1.123:554/stream1";
            camera.OnvifPort = onvif.Port;
            camera.Username = Username;
            camera.Password = Password;
        });
        var (_, dialog) = await OpenEditDialogAsync(stored.Name);
        await Assertions.Expect(ReadButton(dialog)).ToBeEnabledAsync();

        // Act
        await StreamAddressField(dialog).FillAsync("rtsp://127.0.0.1");

        // Assert
        await Assertions.Expect(ReadButton(dialog)).ToBeDisabledAsync();

        // Act
        await dialog.GetByLabel("Password", new() { Exact = true }).FillAsync(Password);
        await ReadButton(dialog).ClickAsync();

        // Assert
        await Assertions.Expect(StreamAddressField(dialog)).ToHaveValueAsync(server.Url.AbsoluteUri);
    }

    [Fact]
    public async Task WhenAddressesOfAnExistingCameraAreRead_ThenTheStoredPasswordIsUsedAndNothingChangesBeforeSaving()
    {
        // Arrange
        await using var server = CreateServer();
        await using var onvif = CreateOnvifServer(server);
        await using var stored = await _fixture.AddStoredSubjectAsync<RtspCamera>(camera =>
        {
            camera.StreamUrl = "rtsp://127.0.0.1/old";
            camera.Username = Username;
            camera.Password = Password;
        });
        var (_, dialog) = await OpenEditDialogAsync(stored.Name);
        await dialog.GetByLabel("ONVIF port (optional)", new() { Exact = true }).FillAsync($"{onvif.Port}");

        // Act
        await ReadButton(dialog).ClickAsync();
        await Assertions.Expect(StreamAddressField(dialog)).ToHaveValueAsync(server.Url.AbsoluteUri);

        // Assert
        Assert.Equal(("rtsp://127.0.0.1/old", null, null), (stored.Subject.StreamUrl, stored.Subject.LowResolutionStreamUrl, stored.Subject.OnvifPort));

        // Act
        await SaveAsync(dialog);

        // Assert
        Assert.Equal(
            (server.Url.AbsoluteUri, server.LowResolutionUrl.AbsoluteUri, onvif.Port),
            (stored.Subject.StreamUrl, stored.Subject.LowResolutionStreamUrl, stored.Subject.OnvifPort));
    }

    [Fact]
    public async Task WhenReportingMotionIsTurnedOn_ThenTheCameraReportsItAfterSaving()
    {
        // Arrange
        await using var server = CreateServer();
        await using var onvif = CreateOnvifServer(server);
        await using var stored = await _fixture.AddStoredSubjectAsync<RtspCamera>(camera =>
        {
            camera.StreamUrl = server.Url.ToString();
            camera.Username = Username;
            camera.Password = Password;
        });
        var (page, dialog) = await OpenEditDialogAsync(stored.Name);
        var motion = dialog.GetByRole(AriaRole.Switch, new() { Name = "Report motion" });
        await Assertions.Expect(motion).ToBeDisabledAsync();
        await dialog.GetByLabel("ONVIF port (optional)", new() { Exact = true }).FillAsync($"{onvif.Port}");

        await Assertions.Expect(motion).ToBeEnabledAsync();

        // Act
        await motion.CheckAsync(new() { Force = true });
        foreach (var (width, height) in new[] { (390, 844), (1440, 900) })
        {
            await page.SetViewportSizeAsync(width, height);
            await motion.ScrollIntoViewIfNeededAsync();
            await SaveScreenshotAsync(page, $"{width}x{height}-motion");
        }

        Assert.False(stored.Subject.DetectMotion);
        await SaveAsync(dialog);
        onvif.Notify(TestOnvifServer.CreateNotification("tns1:RuleEngine/CellMotionDetector/Motion", "IsMotion", "true"));

        // Assert
        Assert.True(stored.Subject.DetectMotion);
        await AsyncTestHelpers.WaitUntilAsync(() => stored.Subject.IsPresent == true, () => $"No motion: {stored.Subject.MotionStatusMessage}");
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("rtsp://127.0.0.1/typed-low", " The low resolution address below was not changed.")]
    public async Task WhenCameraHasOnlyOneStream_ThenTheMessageSaysSoAndTheTypedLowResolutionAddressStays(string typed, string addition)
    {
        // Arrange
        await using var onvif = new TestOnvifServer { Profiles = [new("main", "H264", 640, 360, "rtsp://127.0.0.2/live")] };
        var page = await _fixture.CreatePageAsync();
        var dialog = await PickDiscoveredCameraAsync(page, onvif);
        await LowResolutionStreamAddressField(dialog).FillAsync(typed);

        // Act
        await ReadButton(dialog).ClickAsync();

        // Assert
        await Assertions.Expect(dialog.GetByTestId("camera-addresses-read")).ToHaveTextAsync(
            $"The stream address comes from the camera, which names no other stream of this video in H.264.{addition} Select Test to see a picture of the camera.");
        await Assertions.Expect(StreamAddressField(dialog)).ToHaveValueAsync("rtsp://127.0.0.1/live");
        await Assertions.Expect(LowResolutionStreamAddressField(dialog)).ToHaveValueAsync(typed);
    }

    [Fact]
    public async Task WhenFormIsEditedWhileAddressesAreRead_ThenTheReadingIsCanceledAndTheTypedAddressStays()
    {
        // Arrange
        await using var onvif = new TestOnvifServer { Ignores = "GetCapabilities" };
        var page = await _fixture.CreatePageAsync();
        var dialog = await OpenCreateDialogAsync(page, "EditedDuringReading");
        await StreamAddressField(dialog).FillAsync("rtsp://127.0.0.1/typed");
        await dialog.GetByLabel("ONVIF port (optional)", new() { Exact = true }).FillAsync($"{onvif.Port}");
        await ReadButton(dialog).ClickAsync();
        await Assertions.Expect(dialog.GetByRole(AriaRole.Progressbar)).ToBeVisibleAsync();
        await AsyncTestHelpers.WaitUntilAsync(() => onvif.ReceivedRequests.Count == 1, message: "The camera was not asked");

        // Act
        await LowResolutionStreamAddressField(dialog).FillAsync("rtsp://127.0.0.1/typed-low");

        // Assert
        await Assertions.Expect(dialog.GetByRole(AriaRole.Progressbar)).ToHaveCountAsync(0);
        await Assertions.Expect(StreamAddressField(dialog)).ToHaveValueAsync("rtsp://127.0.0.1/typed");
        await Assertions.Expect(LowResolutionStreamAddressField(dialog)).ToHaveValueAsync("rtsp://127.0.0.1/typed-low");
        await Assertions.Expect(dialog.GetByTestId("camera-read-error")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task WhenAddressFieldShowsThatItIsRequired_ThenReadingTheAddressesClearsTheError()
    {
        // Arrange
        await using var server = CreateServer();
        await using var onvif = CreateOnvifServer(server);
        var page = await _fixture.CreatePageAsync();
        var dialog = await PickDiscoveredCameraAsync(page, onvif);
        var error = dialog.GetByText("The stream address is required.");
        await StreamAddressField(dialog).FillAsync("rtsp://");
        await StreamAddressField(dialog).FillAsync("");
        await StreamAddressField(dialog).BlurAsync();
        await Assertions.Expect(error).ToBeVisibleAsync();
        await FillLoginAsync(dialog, Password);

        // Act
        await ReadButton(dialog).ClickAsync();

        // Assert
        await Assertions.Expect(StreamAddressField(dialog)).ToHaveValueAsync(server.Url.AbsoluteUri);
        await Assertions.Expect(error).ToHaveCountAsync(0);
        await Assertions.Expect(SubjectSetupDialogTests.CreateButton(page)).ToBeEnabledAsync();
    }

    [Theory]
    [InlineData(390, 844)]
    [InlineData(820, 1180)]
    [InlineData(1440, 900)]
    public async Task WhenCameraIsDiscoveredOnTheScreenOfADevice_ThenTheDialogFitsWithoutHorizontalScrolling(int width, int height)
    {
        // Arrange
        await using var server = CreateServer();
        await using var onvif = CreateOnvifServer(server);
        var page = await _fixture.CreatePageAsync();
        var dialog = await PickDiscoveredCameraAsync(page, onvif);
        await page.SetViewportSizeAsync(width, height);
        await ExpectToFitAsync(page, width);
        await SaveScreenshotAsync(page, $"{width}x{height}-discovered");
        await FillLoginAsync(dialog, Password);

        // Act
        await ReadButton(dialog).ClickAsync();

        // Assert
        var message = dialog.GetByTestId("camera-addresses-read");
        await Assertions.Expect(message).ToBeInViewportAsync(new() { Ratio = 1 });
        await ExpectToFitAsync(page, width);
        await SaveScreenshotAsync(page, $"{width}x{height}-read");
    }

    private static TestRtspServer CreateServer() => new() { Username = Username, Password = Password };

    /// <summary>The field of an input with its label, help and error.</summary>
    private static ILocator GetField(ILocator input) =>
        input.Locator("xpath=ancestor::div[contains(concat(' ', normalize-space(@class), ' '), ' mud-input-control ')][1]");

    private static ILocator SaveButton(ILocator dialog) => dialog.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true });

    /// <summary>The ONVIF services of the camera, which name another host in all addresses.</summary>
    private static TestOnvifServer CreateOnvifServer(TestRtspServer server) => new()
    {
        Username = Username,
        Password = Password,
        Profiles =
        [
            new("main", "H264", 640, 360, $"rtsp://{TestOnvifServer.AnnouncedHost}:{server.Url.Port}{server.Url.AbsolutePath}"),
            new("minor", "H264", 320, 180, $"rtsp://{TestOnvifServer.AnnouncedHost}:{server.Url.Port}{server.LowResolutionUrl.AbsolutePath}")
        ]
    };

    private static ILocator StreamAddressField(ILocator dialog) => dialog.GetByLabel("Stream address", new() { Exact = true });

    private static ILocator LowResolutionStreamAddressField(ILocator dialog) =>
        dialog.GetByLabel("Low resolution stream address (optional)", new() { Exact = true });

    private static ILocator ReadButton(ILocator dialog) => dialog.GetByRole(AriaRole.Button, new() { Name = "Read addresses", Exact = true });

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

    private async Task<ILocator> PickDiscoveredCameraAsync(IPage page, TestOnvifServer onvif)
    {
        var udpDiscovery = (TestUdpDiscovery)_fixture.ServerServices.GetRequiredService<IUdpDiscovery>();
        udpDiscovery.MulticastAnswers = [new UdpDatagram(onvif.CreateDiscoveryAnswer("Driveway", "Model 1"), IPAddress.Loopback)];
        try
        {
            await SubjectSetupDialogTests.OpenDialogAsync(_fixture, page);
            var dialog = SubjectSetupDialogTests.Dialog(page);
            await dialog.GetByTestId("picker-mode-discover").ClickAsync();
            await dialog.GetByTestId("discovery-row").Filter(new() { HasText = "Model 1, 127.0.0.1" }).ClickAsync();
            await Assertions.Expect(SubjectSetupDialogTests.DialogTitle(page)).ToHaveTextAsync("Create RTSP camera");
            return dialog;
        }
        finally
        {
            udpDiscovery.MulticastAnswers = [];
        }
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
        await StreamAddressField(dialog).FillAsync(server.Url.ToString());
        await FillLoginAsync(dialog, password);
    }

    private static async Task FillLoginAsync(ILocator dialog, string password)
    {
        await dialog.GetByLabel("Username", new() { Exact = true }).FillAsync(Username);
        await dialog.GetByLabel("Password", new() { Exact = true }).FillAsync(password);
    }

    private static async Task ExpectToFitAsync(IPage page, int width)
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
