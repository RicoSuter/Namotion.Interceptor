using System.Globalization;
using System.Xml.Linq;
using HomeBlaze.Abstractions;
using HomeBlaze.Cameras.Abstractions;
using Namotion.Devices.RtspCameras.Tests.Testing;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Transactions;

namespace Namotion.Devices.RtspCameras.Tests.Onvif;

public class RtspCameraPositionTests
{
    private const string GetStatus = "GetStatus";
    private const string Move = "ContinuousMove";
    private const string MoveToPosition = "AbsoluteMove";
    private const string NotOffered = "The camera cannot move to a position over ONVIF.";
    private const string PanTiltSpace = "http://www.onvif.org/ver10/tptz/PanTiltSpaces/PositionGenericSpace";
    private const string ZoomSpace = "http://www.onvif.org/ver10/tptz/ZoomSpaces/PositionGenericSpace";

    private static readonly CameraMovementCapabilities Everything = new() { CanPan = true, CanTilt = true, CanZoom = true };
    private static readonly CameraMovementCapabilities PanAndTilt = new() { CanPan = true, CanTilt = true };
    private static readonly CameraMovementCapabilities ZoomOnly = new() { CanZoom = true };

    private static readonly TimeSpan OneSecond = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan FirstDelay = TimeSpan.FromSeconds(1.5);

    private readonly TimerRecordingTimeProvider _timeProvider = new();
    private readonly RecordingLogger<RtspCamera> _logger = new();

    [Fact]
    public async Task WhenCameraStarts_ThenItsPositionIsReadOnce()
    {
        // Arrange
        await using var server = CreateServer(TestOnvifServer.CreatePosition("0.5", "-0.25"), PanAndTilt);

        // Act
        var camera = await StartAsync(server);
        _timeProvider.Advance(TimeSpan.FromMinutes(1));

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => GetPosition(camera) == (0.5m, -0.25m, null));
        Assert.Equal(["GetCapabilities", "GetProfiles", GetStatus], GetActions(server));
        AssertBody("""<GetStatus xmlns="http://www.onvif.org/ver20/ptz/wsdl"><ProfileToken>main</ProfileToken></GetStatus>""", server.ReceivedRequests[^1]);
        Assert.Equal((ServiceStatus.Running, null), (camera.Status, camera.StatusMessage));
        Assert.DoesNotContain(FirstDelay, _timeProvider.DueTimes);
        Assert.Empty(_logger.Entries);
    }

    [Theory]
    [InlineData("""<PanTilt x="1" y="-1"/><Zoom x="0"/>""", 1.0, -1.0, 0.0)]
    [InlineData($"""<PanTilt x="0.1" y="0.2" space="{PanTiltSpace}"/><Zoom x="0.3" space="{ZoomSpace}"/>""", 0.1, 0.2, 0.3)]
    [InlineData("""<PanTilt x="-1e-05" y="+0.2"/>""", -0.00001, 0.2, null)]
    [InlineData("""<Zoom x="0.75"/>""", null, null, 0.75)]
    [InlineData("""<PanTilt x="1.01" y="-1.01"/><Zoom x="-0.1"/>""", null, null, null)]
    [InlineData("""<PanTilt x="0.1"/><Zoom/>""", 0.1, null, null)]
    [InlineData("""<PanTilt x="left" y="0,5"/><Zoom x="NaN"/>""", null, null, null)]
    [InlineData("""<PanTilt x="0.1" y="0.2" space="http://www.onvif.org/ver10/tptz/PanTiltSpaces/SphericalPositionSpace"/><Zoom x="0.5"/>""", null, null, 0.5)]
    [InlineData("", null, null, null)]
    public async Task WhenCameraReportsItsPosition_ThenOnlyWhatItSaysInTheGenericRangeIsShown(string position, double? pan, double? tilt, double? zoom)
    {
        // Arrange
        await using var server = CreateServer(position);
        var camera = CreateCamera(server.Port);

        // Act
        await camera.StartAsync(CancellationToken.None);
        await WaitForReadingsAsync(server, 1);
        await MoveAsync(camera);
        await AdvanceToReadingAsync(server, FirstDelay, 1, 2);
        await WaitForDelaysAsync(OneSecond, 1); // Starts after the position is taken over

        // Assert
        Assert.Equal(((decimal?)pan, (decimal?)tilt, (decimal?)zoom), GetPosition(camera));
        Assert.Empty(_logger.Entries);
    }

    [Fact]
    public async Task WhenCameraWasMoved_ThenThePositionIsReadUntilItStays()
    {
        // Arrange
        var position = "0";
        await using var server = CreateServer(
            action => action == GetStatus ? TestOnvifServer.CreateStatus(TestOnvifServer.CreatePosition(position, "0")) : null);
        var camera = await StartAsync(server);

        // Act
        await MoveAsync(camera);

        // Assert
        position = "0.1";
        await AdvanceToReadingAsync(server, FirstDelay, 1, 2);
        await WaitForPanAsync(camera, 0.1m);
        position = "0.2";
        await AdvanceToReadingAsync(server, OneSecond, 1, 3);
        await WaitForPanAsync(camera, 0.2m);
        await AdvanceToReadingAsync(server, OneSecond, 2, 4);
        await WaitUntilNothingIsReadAsync(server, camera);
        Assert.Equal(2, CountDelays(OneSecond));
        Assert.Equal([GetStatus, Move, GetStatus, GetStatus, GetStatus], GetActions(server).Skip(2).Take(5));
        Assert.Equal((0.2m, 0m, null), GetPosition(camera));
    }

    [Theory]
    [InlineData(0.5, -1.0, null, $"""<PanTilt x="0.5" y="-1" space="{PanTiltSpace}" xmlns="http://www.onvif.org/ver10/schema"/>""")]
    [InlineData(null, null, 0.25, $"""<Zoom x="0.25" space="{ZoomSpace}" xmlns="http://www.onvif.org/ver10/schema"/>""")]
    [InlineData(-0.5, 0.0, 1.0, $"""<PanTilt x="-0.5" y="0" space="{PanTiltSpace}" xmlns="http://www.onvif.org/ver10/schema"/><Zoom x="1" space="{ZoomSpace}" xmlns="http://www.onvif.org/ver10/schema"/>""")]
    public async Task WhenCameraIsMovedToAPosition_ThenOnlyWhatIsGivenIsSent(double? pan, double? tilt, double? zoom, string position)
    {
        // Arrange
        await using var server = CreateServer();
        var camera = await StartAsync(server);
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("de-DE"); // Writes a decimal comma

        // Act
        try
        {
            await MoveToPositionAsync(camera, (decimal?)pan, (decimal?)tilt, (decimal?)zoom);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }

        // Assert
        AssertBody(
            $"""<AbsoluteMove xmlns="http://www.onvif.org/ver20/ptz/wsdl"><ProfileToken>main</ProfileToken><Position>{position}</Position></AbsoluteMove>""",
            server.ReceivedRequests[^1]);
    }

    [Fact]
    public async Task WhenAMovementToAPositionIsStopped_ThenThePositionIsReadUntilItStays()
    {
        // Arrange
        var positions = new Queue<string>(["0", "0.1", "0.2", "0.3", "0.3"]);
        await using var server = CreateServer(action => action == GetStatus ? CreateNextStatus() : null);
        var camera = await StartAsync(server);
        await MoveToPositionAsync(camera, 1, 0, null);
        await AdvanceToReadingAsync(server, FirstDelay, 1, 2);
        await WaitForPanAsync(camera, 0.1m);

        // Act
        await camera.StopMovementAsync(CancellationToken.None);

        // Assert
        await AdvanceToReadingAsync(server, FirstDelay, 2, 3);
        await WaitForPanAsync(camera, 0.2m);
        await AdvanceToReadingAsync(server, OneSecond, 2, 4);
        await WaitForPanAsync(camera, 0.3m);
        await AdvanceToReadingAsync(server, OneSecond, 3, 5);
        await WaitUntilNothingIsReadAsync(server, camera);
        Assert.Equal(3, CountDelays(OneSecond));
        Assert.Equal([MoveToPosition, GetStatus, "Stop", GetStatus, GetStatus, GetStatus], GetActions(server).Skip(3).Take(6));

        TestOnvifServer.Answer CreateNextStatus() =>
            TestOnvifServer.CreateStatus(TestOnvifServer.CreatePosition(positions.TryDequeue(out var position) ? position : "0.3", "0"));
    }

    [Fact]
    public async Task WhenThePositionKeepsChanging_ThenItIsReadForAtMost30Seconds()
    {
        // Arrange
        var count = 0;
        await using var server = CreateServer(
            action => action == GetStatus ? TestOnvifServer.CreateStatus(TestOnvifServer.CreatePosition($"0.{++count}", "0")) : null);
        var camera = await StartAsync(server);

        // Act
        await MoveAsync(camera);
        await AdvanceToReadingAsync(server, FirstDelay, 1, 2);
        for (var second = 1; second <= 28; second++)
        {
            await AdvanceToReadingAsync(server, OneSecond, second, second + 2);
        }

        // Assert: the last reading was after 29.5 seconds.
        await AsyncTestHelpers.WaitUntilAsync(() => camera.Pan == 0.30m);
        await WaitUntilNothingIsReadAsync(server, camera);
        Assert.Equal(28, CountDelays(OneSecond));
    }

    [Fact]
    public async Task WhenAButtonIsHeld_ThenNoReadingIsAddedUntilItIsReleased()
    {
        // Arrange
        await using var server = CreateServer();
        var camera = await StartAsync(server);

        // Act: a held button moves the camera every second.
        for (var second = 1; second <= 5; second++)
        {
            await MoveAsync(camera);
            await WaitForDelaysAsync(FirstDelay, second);
            _timeProvider.Advance(OneSecond);
        }

        await camera.StopMovementAsync(CancellationToken.None);

        // Assert
        Assert.Equal([Move, Move, Move, Move, Move, "Stop"], GetActions(server).Skip(3));
        await AdvanceToReadingAsync(server, FirstDelay, 6, 2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenAReadingIsNotAnswered_ThenACommandDoesNotWaitForIt(bool isReadingAfterAMove)
    {
        // Arrange
        await using var server = new TestOnvifServer { Profiles = [Profile(Everything)], Ignores = GetStatus };
        var camera = CreateCamera(server.Port);
        await camera.StartAsync(CancellationToken.None);
        await WaitForReadingsAsync(server, 1);
        if (isReadingAfterAMove)
        {
            await MoveAsync(camera);
            await AdvanceToReadingAsync(server, FirstDelay, 1, 2);
        }

        // Act: the clock does not go on, so nothing ends the reading but the command.
        await MoveAsync(camera);

        // Assert
        Assert.Equal(Move, server.ReceivedRequests[^1].Action);
        Assert.Empty(_logger.Entries);
    }

    [Fact]
    public async Task WhenAnswersToAHeldButtonTakeLong_ThenNoReadingIsAddedUntilItIsReleased()
    {
        // Arrange
        var answers = new TaskCompletionSource();
        await using var server = new TestOnvifServer
        {
            Profiles = [Profile(Everything)],
            AnswersAfter = action => action == Move ? Volatile.Read(ref answers).Task.WaitAsync(TestTimeouts.Default) : Task.CompletedTask
        };
        var camera = await StartAsync(server);

        // Act: the button moves the camera again as soon as the answer is there.
        for (var count = 1; count <= 5; count++)
        {
            var move = MoveAsync(camera);
            await WaitForRequestsAsync(server, Move, count);
            _timeProvider.Advance(TimeSpan.FromSeconds(1.9));
            Interlocked.Exchange(ref answers, new TaskCompletionSource()).SetResult();
            await move;
            await WaitForDelaysAsync(FirstDelay, count); // Has just started
        }

        await camera.StopMovementAsync(CancellationToken.None);

        // Assert
        Assert.Equal([Move, Move, Move, Move, Move, "Stop"], GetActions(server).Skip(3));
        await AdvanceToReadingAsync(server, FirstDelay, 6, 2);
    }

    [Fact]
    public async Task WhenThePositionIsAskedForWhileACommandWaits_ThenTheCommandIsStillSent()
    {
        // Arrange
        var answers = new TaskCompletionSource();
        await using var server = CreateHeldServer(answers);
        var camera = await StartAsync(server);
        var sent = MoveAsync(camera);
        await WaitForRequestsAsync(server, Move, 1);
        var waiting = MoveToPositionAsync(camera, 0.5m, 0.5m, null);

        // Act
        await camera.GetMovementCapabilitiesAsync(CancellationToken.None);
        answers.SetResult();
        await Task.WhenAll(sent, waiting);

        // Assert
        Assert.Equal([Move, MoveToPosition], GetActions(server).Skip(3));
    }

    [Theory]
    [InlineData(MoveToPosition, Move)]
    [InlineData(MoveToPosition, "Stop")]
    [InlineData(Move, MoveToPosition)]
    public async Task WhenACommandWaits_ThenALaterOneReplacesIt(string waitingAction, string laterAction)
    {
        // Arrange
        var answers = new TaskCompletionSource();
        await using var server = CreateHeldServer(answers);
        var camera = await StartAsync(server);
        var sent = MoveAsync(camera);
        await WaitForRequestsAsync(server, Move, 1);

        // Act
        var waiting = RunAsync(waitingAction);
        var later = RunAsync(laterAction);
        answers.SetResult();
        await Task.WhenAll(sent, waiting, later);

        // Assert
        Assert.Equal([Move, laterAction], GetActions(server).Skip(3));

        Task RunAsync(string action) => action switch
        {
            MoveToPosition => MoveToPositionAsync(camera, 0.5m, 0.5m, null),
            Move => MoveAsync(camera),
            _ => camera.StopMovementAsync(CancellationToken.None)
        };
    }

    [Fact]
    public async Task WhenCallerOfAMovementToAPositionCancels_ThenCameraIsStopped()
    {
        // Arrange
        var answers = new TaskCompletionSource();
        await using var server = CreateHeldServer(answers, MoveToPosition);
        var camera = await StartAsync(server);
        using var cancellation = new CancellationTokenSource();
        var move = MoveToPositionAsync(camera, 1, 0, null, cancellation.Token);
        await WaitForRequestsAsync(server, MoveToPosition, 1);

        // Act
        await cancellation.CancelAsync();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => move);
        answers.SetResult();
        await WaitForRequestsAsync(server, "Stop", 1);
        Assert.Equal([MoveToPosition, "Stop"], GetActions(server).Skip(3));
    }

    [Fact]
    public async Task WhenTheCapabilitiesAreAskedFor_ThenThePositionIsReadOnce()
    {
        // Arrange
        var position = "0.1";
        await using var server = CreateServer(
            action => action == GetStatus ? TestOnvifServer.CreateStatus(TestOnvifServer.CreatePosition(position, "0")) : null);
        var camera = await StartAsync(server);
        await WaitForPanAsync(camera, 0.1m);
        position = "0.2";

        // Act
        await WaitUntilNothingIsReadAsync(server, camera);

        // Assert
        await WaitForPanAsync(camera, 0.2m);
        Assert.Equal(0, CountDelays(FirstDelay) + CountDelays(OneSecond));
    }

    [Fact]
    public async Task WhenReadingFails_ThenThePositionIsUnknownAndCameraStillMoves()
    {
        // Arrange
        var fails = false;
        await using var server = CreateServer(action => fails && action == GetStatus ? TestOnvifServer.CreateFault("Busy") : null);
        var camera = await StartAsync(server);
        await WaitForPanAsync(camera, 0);

        // Act
        fails = true;
        await MoveAsync(camera);
        await AdvanceToReadingAsync(server, FirstDelay, 1, 2);
        await AdvanceToReadingAsync(server, OneSecond, 1, 3);

        // Assert
        await WaitForPanAsync(camera, null);
        await MoveAsync(camera);
        Assert.Equal((null, null, null), GetPosition(camera));
        Assert.Equal((ServiceStatus.Running, null), (camera.Status, camera.StatusMessage));
        Assert.Equal($"The position of the camera is not known. {GetMessage(server, "answered with error 400.")}", Assert.Single(_logger.Entries).Message);

        // Act
        fails = false;
        await AdvanceToReadingAsync(server, FirstDelay, 2, 4);

        // Assert
        await WaitForPanAsync(camera, 0);
        Assert.Single(_logger.Entries);
    }

    [Fact]
    public async Task WhenReadingsFailWhileTheCameraMoves_ThenThePositionIsReadUntilItStays()
    {
        // Arrange
        var fails = false;
        await using var server = CreateServer(action => fails && action == GetStatus ? TestOnvifServer.CreateFault("Busy") : null);
        var camera = await StartAsync(server);
        fails = true;
        await MoveAsync(camera);

        // Act
        await AdvanceToReadingAsync(server, FirstDelay, 1, 2);
        await AdvanceToReadingAsync(server, OneSecond, 1, 3);
        await AdvanceToReadingAsync(server, OneSecond, 2, 4);
        fails = false;
        await AdvanceToReadingAsync(server, OneSecond, 3, 5);
        await WaitForPanAsync(camera, 0);
        await AdvanceToReadingAsync(server, OneSecond, 4, 6);

        // Assert
        await WaitUntilNothingIsReadAsync(server, camera);
        Assert.Equal(4, CountDelays(OneSecond));
        Assert.Single(_logger.Entries);
    }

    [Fact]
    public async Task WhenCameraDoesNotAnswerAtTheStart_ThenThePositionIsReadAfterTheNextCommand()
    {
        // Arrange
        var fails = true;
        await using var server = CreateServer(action => fails && action == "GetProfiles" ? TestOnvifServer.CreateFault("Busy") : null);
        var camera = CreateCamera(server.Port);
        await camera.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => _logger.Entries.Count > 0);
        var before = GetPosition(camera);

        // Act
        fails = false;
        await MoveAsync(camera);
        await AdvanceToReadingAsync(server, FirstDelay, 1, 1);

        // Assert
        Assert.Equal((null, null, null), before);
        await WaitForPanAsync(camera, 0);
    }

    [Fact]
    public async Task WhenTheLoginIsRefusedForThePosition_ThenItIsReadOnceAMinuteAndTheCameraStillMoves()
    {
        // Arrange
        var isRefused = true;
        await using var server = CreateServer(action => isRefused && action == GetStatus ? TestOnvifServer.CreateFault("NotAuthorized") : null);
        var camera = CreateCamera(server.Port);
        await camera.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => _logger.Entries.Count > 0);

        // Act
        await MoveToPositionAsync(camera, 0, 0, null);
        await WaitForDelaysAsync(FirstDelay, 1);
        _timeProvider.Advance(FirstDelay);
        await WaitForDelaysAsync(OneSecond, 1); // Read again without a request
        await MoveAsync(camera);
        var actions = GetActions(server);
        await WaitForDelaysAsync(FirstDelay, 2);
        isRefused = false;
        _timeProvider.Advance(TimeSpan.FromMinutes(1));

        // Assert
        Assert.Equal(["GetCapabilities", "GetProfiles", GetStatus, MoveToPosition, Move], actions);
        await WaitForPanAsync(camera, 0);
        Assert.Single(_logger.Entries);
    }

    [Fact]
    public async Task WhenTheLoginIsRefusedForThePositionAfterAMovement_ThenTheCameraIsStillStopped()
    {
        // Arrange
        var isRefused = false;
        await using var server = CreateServer(action => isRefused && action == GetStatus ? TestOnvifServer.CreateFault("NotAuthorized") : null);
        var camera = await StartAsync(server);
        await WaitForPanAsync(camera, 0);
        isRefused = true;
        await MoveToPositionAsync(camera, 0, 0, null);
        await WaitForDelaysAsync(FirstDelay, 1);
        _timeProvider.Advance(FirstDelay);
        await WaitForPanAsync(camera, null);

        // Act
        await camera.StopMovementAsync(CancellationToken.None);

        // Assert
        Assert.Equal(["GetCapabilities", "GetProfiles", GetStatus, MoveToPosition, GetStatus, "Stop"], GetActions(server));
    }

    [Fact]
    public async Task WhenTheLoginIsRefusedForAMovement_ThenThePositionIsNotReadEither()
    {
        // Arrange
        await using var server = CreateServer(action => action == Move ? TestOnvifServer.CreateFault("NotAuthorized") : null);
        var camera = await StartAsync(server);
        await WaitForPanAsync(camera, 0);

        // Act
        await Assert.ThrowsAsync<CameraException>(() => MoveAsync(camera));
        await WaitForDelaysAsync(FirstDelay, 1);
        _timeProvider.Advance(FirstDelay);
        await WaitForPanAsync(camera, null);

        // Assert
        Assert.Equal(["GetCapabilities", "GetProfiles", GetStatus, Move], GetActions(server));
    }

    [Fact]
    public async Task WhenConfigurationIsApplied_ThenThePositionIsUnknownUntilItIsReadWithTheNewOne()
    {
        // Arrange
        var answers = new TaskCompletionSource();
        await using var server = CreateServer();
        await using var newServer = new TestOnvifServer
        {
            Profiles = [Profile(Everything)],
            Position = TestOnvifServer.CreatePosition("0.7", "0.8"),
            AnswersAfter = action => action == GetStatus ? answers.Task.WaitAsync(TestTimeouts.Default) : Task.CompletedTask
        };
        var camera = await StartAsync(server);
        await WaitForPanAsync(camera, 0);

        // Act
        camera.OnvifPort = newServer.Port;
        await camera.ApplyConfigurationAsync(CancellationToken.None);

        // Assert
        Assert.Equal((null, null, null), GetPosition(camera));
        await WaitForReadingsAsync(newServer, 1);
        answers.SetResult();
        await AsyncTestHelpers.WaitUntilAsync(() => GetPosition(camera) == (0.7m, 0.8m, null));
        Assert.Equal(1, CountRequests(server, GetStatus));
    }

    [Fact]
    public async Task WhenCameraIsStoppedWhileItsPositionIsRead_ThenItStaysUnknown()
    {
        // Arrange
        await using var server = new TestOnvifServer { Profiles = [Profile(Everything)], Ignores = GetStatus };
        var camera = CreateCamera(server.Port);
        await camera.StartAsync(CancellationToken.None);
        await WaitForReadingsAsync(server, 1);
        await MoveAsync(camera);
        await WaitForDelaysAsync(FirstDelay, 1);

        // Act
        await camera.StopAsync(CancellationToken.None);
        _timeProvider.Advance(FirstDelay);

        // Assert
        Assert.Equal((null, null, null), GetPosition(camera));
        Assert.Equal([GetStatus, Move], GetActions(server).Skip(2));
        Assert.Empty(_logger.Entries);
    }

    [Theory]
    [InlineData(1.01, 0.0, null, "Pan must be from -100 % to 100 %.")]
    [InlineData(-1.01, null, null, "Pan must be from -100 % to 100 %.")]
    [InlineData(0.0, -1.01, null, "Tilt must be from -100 % to 100 %.")]
    [InlineData(0.0, 0.0, -0.01, "Zoom must be from 0 % to 100 %.")]
    [InlineData(null, null, 1.01, "Zoom must be from 0 % to 100 %.")]
    public async Task WhenThePositionIsOutOfRange_ThenMovingThrowsWithoutARequest(double? pan, double? tilt, double? zoom, string message)
    {
        // Arrange
        await using var server = CreateServer();
        var camera = await StartAsync(server);

        // Act
        var failure = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => MoveToPositionAsync(camera, (decimal?)pan, (decimal?)tilt, (decimal?)zoom));

        // Assert
        Assert.Equal(message, failure.Message);
        Assert.Equal(["GetCapabilities", "GetProfiles", GetStatus], GetActions(server));
        Assert.Equal(0, CountDelays(FirstDelay));
    }

    [Theory]
    [InlineData(0.5, null, null, "The camera moves pan and tilt only together, so give both or none.")]
    [InlineData(null, 0.5, 0.5, "The camera moves pan and tilt only together, so give both or none.")]
    [InlineData(null, null, null, "No position is given.")]
    public async Task WhenThePositionIsNotComplete_ThenMovingThrowsWithoutARequest(double? pan, double? tilt, double? zoom, string message)
    {
        // Arrange
        await using var server = CreateServer();
        var camera = await StartAsync(server);

        // Act
        var failure = await Assert.ThrowsAsync<ArgumentException>(() => MoveToPositionAsync(camera, (decimal?)pan, (decimal?)tilt, (decimal?)zoom));

        // Assert
        Assert.Equal(message, failure.Message);
        Assert.Equal(["GetCapabilities", "GetProfiles", GetStatus], GetActions(server));
        Assert.Equal(0, CountDelays(FirstDelay));
    }

    public static TheoryData<bool, CameraMovementCapabilities, double?, double?, string> NotOfferedPositions => new()
    {
        { false, Everything, 0, null, NotOffered },
        { false, Everything, null, 0, NotOffered },
        { true, ZoomOnly, 0, 0, NotOffered },
        { true, PanAndTilt, null, 0, "The camera cannot zoom to a position over ONVIF." }
    };

    [Theory]
    [MemberData(nameof(NotOfferedPositions))]
    public async Task WhenCameraDoesNotOfferAPosition_ThenItRefusesWithAMessageAndStillMoves(
        bool offersPositions, CameraMovementCapabilities capabilities, double? panAndTilt, double? zoom, string message)
    {
        // Arrange
        await using var server = new TestOnvifServer { Profiles = [Profile(capabilities)], OffersPositions = offersPositions };
        var camera = await StartAsync(server);

        // Act
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(
            () => MoveToPositionAsync(camera, (decimal?)panAndTilt, (decimal?)panAndTilt, (decimal?)zoom));
        await camera.StopMovementAsync(CancellationToken.None);

        // Assert
        Assert.Equal(message, failure.Message);
        Assert.Equal([GetStatus, "Stop"], GetActions(server).Skip(2));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    public async Task WhenOnvifPortIsMissingOrInvalid_ThenThePositionIsUnknownAndCannotBeChanged(int? port)
    {
        // Arrange
        var camera = CreateCamera(port);
        await camera.StartAsync(CancellationToken.None);

        // Act
        await camera.GetMovementCapabilitiesAsync(CancellationToken.None);
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => MoveToPositionAsync(camera, 0, 0, null));

        // Assert
        Assert.Equal("The camera has no valid ONVIF port.", failure.Message);
        Assert.Equal((null, null, null), GetPosition(camera));
        Assert.Empty(_logger.Entries);
    }

    [Fact]
    public async Task WhenCameraHasNoMovement_ThenItsPositionIsNotAskedFor()
    {
        // Arrange
        await using var server = new TestOnvifServer { Profiles = [Profile(null)] };
        var camera = CreateCamera(server.Port);

        // Act
        await camera.StartAsync(CancellationToken.None);
        await camera.GetMovementCapabilitiesAsync(CancellationToken.None);
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => MoveToPositionAsync(camera, 0, 0, null));

        // Assert
        Assert.Equal("The camera offers no pan, tilt or zoom over ONVIF.", failure.Message);
        Assert.Equal(["GetCapabilities", "GetProfiles"], GetActions(server));
        Assert.Empty(_logger.Entries);
    }

    [Fact]
    public async Task WhenAListenerOfThePositionStopsTheCamera_ThenThePositionStaysUnknown()
    {
        // Arrange
        await using var server = CreateServer(TestOnvifServer.CreatePosition("0.5", "0.5"));
        var camera = CreateCamera(server.Port);
        var tilts = new List<decimal?>();
        camera.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(RtspCamera.Pan) && camera.Pan is not null)
            {
                camera.StopAsync(CancellationToken.None);
            }
            else if (args.PropertyName == nameof(RtspCamera.Tilt))
            {
                tilts.Add(camera.Tilt);
            }
        };

        // Act
        await camera.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => camera.Status == ServiceStatus.Stopped);
        await camera.StopAsync(CancellationToken.None); // Waits until the position is taken over

        // Assert
        Assert.Equal((null, null, null), GetPosition(camera));
        Assert.All(tilts, Assert.Null);
    }

    [Fact]
    public async Task WhenAListenerOfThePositionThrows_ThenReadingGoesOn()
    {
        // Arrange
        var position = "0";
        await using var server = CreateServer(
            action => action == GetStatus ? TestOnvifServer.CreateStatus(TestOnvifServer.CreatePosition(position, "0")) : null);
        var camera = await StartAsync(server);
        await WaitForPanAsync(camera, 0);
        camera.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(RtspCamera.Pan) && camera.Pan == 0.1m)
            {
                throw new InvalidOperationException("Broken listener");
            }
        };

        // Act
        position = "0.1";
        await MoveAsync(camera);
        await AdvanceToReadingAsync(server, FirstDelay, 1, 2);
        await WaitForDelaysAsync(OneSecond, 1);
        position = "0.2";
        _timeProvider.Advance(OneSecond);

        // Assert
        await WaitForPanAsync(camera, 0.2m);
        Assert.Equal("The state of the camera could not be updated.", Assert.Single(_logger.Entries).Message);
    }

    [Fact]
    public async Task WhenCameraIsMovedInsideATransaction_ThenThePositionIsNotPartOfIt()
    {
        // Arrange
        var position = "0";
        await using var server = CreateServer(
            action => action == GetStatus ? TestOnvifServer.CreateStatus(TestOnvifServer.CreatePosition(position, "0")) : null);
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry().WithTransactions();
        var camera = CreateCamera(server.Port);
        _ = new TestHome(context) { Camera = camera };
        await camera.StartAsync(CancellationToken.None);
        await WaitForPanAsync(camera, 0);

        // Act
        using (await context.BeginTransactionAsync(TransactionFailureHandling.BestEffort))
        {
            position = "0.1";
            await MoveAsync(camera);
            await AdvanceToReadingAsync(server, FirstDelay, 1, 2);
            await WaitForDelaysAsync(OneSecond, 1);
        }

        // Assert
        Assert.Equal(0.1m, camera.Pan);
    }

    private static TestOnvifServer CreateServer(string position, CameraMovementCapabilities? capabilities = null) =>
        new() { Profiles = [Profile(capabilities ?? Everything)], Position = position };

    private static TestOnvifServer CreateServer(Func<string, TestOnvifServer.Answer?>? answerInstead = null) =>
        new() { Profiles = [Profile(Everything)], AnswerInstead = answerInstead };

    /// <summary>A camera that receives every request and answers one action only after the source is completed.</summary>
    private static TestOnvifServer CreateHeldServer(TaskCompletionSource answers, string heldAction = Move) => new()
    {
        Profiles = [Profile(Everything)],
        AnswersAfter = action => action == heldAction ? answers.Task.WaitAsync(TestTimeouts.Default) : Task.CompletedTask
    };

    private static TestOnvifServer.Profile Profile(CameraMovementCapabilities? movement) =>
        new("main", "H264", 1280, 720, $"rtsp://{TestOnvifServer.AnnouncedHost}/stream1", movement);

    private RtspCamera CreateCamera(int? onvifPort) => new(_logger)
    {
        TimeProvider = _timeProvider,
        StreamUrl = "rtsp://127.0.0.1:554/stream1",
        OnvifPort = onvifPort
    };

    /// <summary>Returns a camera whose position was read for the first time.</summary>
    private async Task<RtspCamera> StartAsync(TestOnvifServer server)
    {
        var camera = CreateCamera(server.Port);
        await camera.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => GetPosition(camera) != (null, null, null));
        return camera;
    }

    private static Task MoveAsync(ICameraMovementController camera) =>
        camera.MoveAsync(1, 0, 0, CancellationToken.None).WaitAsync(TestTimeouts.Default);

    private static Task MoveToPositionAsync(
        ICameraPositionController camera, decimal? pan, decimal? tilt, decimal? zoom, CancellationToken cancellationToken = default) =>
        camera.MoveToPositionAsync(pan, tilt, zoom, cancellationToken).WaitAsync(TestTimeouts.Default, CancellationToken.None);

    private static (decimal? Pan, decimal? Tilt, decimal? Zoom) GetPosition(ICameraPositionState camera) => (camera.Pan, camera.Tilt, camera.Zoom);

    private static Task WaitForPanAsync(RtspCamera camera, decimal? pan) =>
        AsyncTestHelpers.WaitUntilAsync(() => camera.Pan == pan, () => $"The pan position is {camera.Pan} instead of {pan}");

    /// <summary>Lets a delay end that was started for the given time, counted from 1, and waits for the reading after it.</summary>
    private async Task AdvanceToReadingAsync(TestOnvifServer server, TimeSpan delay, int delayCount, int readingCount)
    {
        await WaitForDelaysAsync(delay, delayCount);
        Assert.Equal(readingCount - 1, CountRequests(server, GetStatus));
        _timeProvider.Advance(delay);
        await WaitForReadingsAsync(server, readingCount);
    }

    /// <summary>
    /// Asks for the capabilities until that reads the position, which it does only when nothing else is going to read it. The
    /// clock does not go on.
    /// </summary>
    private static Task WaitUntilNothingIsReadAsync(TestOnvifServer server, RtspCamera camera)
    {
        var count = CountRequests(server, GetStatus);
        return AsyncTestHelpers.WaitUntilAsync(() =>
        {
            _ = camera.GetMovementCapabilitiesAsync(CancellationToken.None);
            return CountRequests(server, GetStatus) > count;
        });
    }

    private static Task WaitForReadingsAsync(TestOnvifServer server, int count) => WaitForRequestsAsync(server, GetStatus, count);

    private static Task WaitForRequestsAsync(TestOnvifServer server, string action, int count) => AsyncTestHelpers.WaitUntilAsync(
        () => CountRequests(server, action) >= count, () => $"{count} of {action} in {string.Join(", ", GetActions(server))}");

    private Task WaitForDelaysAsync(TimeSpan delay, int count) => AsyncTestHelpers.WaitUntilAsync(
        () => CountDelays(delay) >= count, () => $"{count} delays of {delay} in {string.Join(", ", _timeProvider.DueTimes)}");

    private int CountDelays(TimeSpan delay) => _timeProvider.DueTimes.Count(dueTime => dueTime == delay);

    private static int CountRequests(TestOnvifServer server, string action) => GetActions(server).Count(received => received == action);

    private static string[] GetActions(TestOnvifServer server) => [.. server.ReceivedRequests.Select(request => request.Action)];

    [AssertionMethod]
    private static void AssertBody(string expected, TestOnvifServer.Request request)
    {
        Assert.Equal("/onvif/ptz_service", request.Path);
        var body = XDocument.Parse(request.Text).Descendants().Single(element => element.Name.LocalName == "Body").Elements().Single();
        Assert.Equal(XElement.Parse(expected).ToString(), body.ToString());
    }

    private static string GetMessage(TestOnvifServer server, string problem) => $"The camera at 127.0.0.1:{server.Port} {problem}";
}
