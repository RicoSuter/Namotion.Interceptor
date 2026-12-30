using System.Globalization;
using System.Xml.Linq;
using HomeBlaze.Cameras.Abstractions;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.RtspCameras.Tests.Testing;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;

namespace Namotion.Devices.RtspCameras.Tests.Onvif;

public class RtspCameraMovementTests
{
    private const string Username = "viewer";
    private const string Password = "correct-horse-battery";
    private const string NotOffered = "The camera offers no pan, tilt or zoom over ONVIF.";

    private static readonly CameraMovementCapabilities Everything = new() { CanPan = true, CanTilt = true, CanZoom = true };
    private static readonly CameraMovementCapabilities PanAndTilt = new() { CanPan = true, CanTilt = true };
    private static readonly CameraMovementCapabilities Zoom = new() { CanZoom = true };
    private static readonly CameraMovementCapabilities Nothing = new();

    [Fact]
    public async Task WhenCameraIsMovedAgain_ThenOnlyTheFirstMoveReadsHowItIsMoved()
    {
        // Arrange
        await using var server = CreateServer(Profile("fixed", null), Profile("main&<1>", Everything));
        var camera = await StartAsync(server);
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("de-DE"); // Writes a decimal comma

        // Act
        try
        {
            await MoveAsync(camera, 0.5, -1, 0);
            await MoveAsync(camera, 0, 0, 0.25);
            await StopAsync(camera);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }

        // Assert
        Assert.Equal(
            ["GetSystemDateAndTime", "GetCapabilities", "GetProfiles", "ContinuousMove", "ContinuousMove", "Stop"],
            server.ReceivedRequests.Select(request => request.Action));
        AssertBody(CreateMove("main&amp;&lt;1&gt;", """<PanTilt x="0.5" y="-1" xmlns="http://www.onvif.org/ver10/schema"/><Zoom x="0" xmlns="http://www.onvif.org/ver10/schema"/>"""), server.ReceivedRequests[3]);
        AssertBody(CreateMove("main&amp;&lt;1&gt;", """<PanTilt x="0" y="0" xmlns="http://www.onvif.org/ver10/schema"/><Zoom x="0.25" xmlns="http://www.onvif.org/ver10/schema"/>"""), server.ReceivedRequests[4]);
        AssertBody(CreateStop("main&amp;&lt;1&gt;", "true", "true"), server.ReceivedRequests[5]);
        Assert.All(server.ReceivedRequests, request => Assert.DoesNotContain(Password, request.Text, StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenCameraOnlyPansAndTilts_ThenZoomIsNotSentAndRefused()
    {
        // Arrange
        await using var server = CreateServer(Profile("main", PanAndTilt));
        var camera = await StartAsync(server);

        // Act
        await MoveAsync(camera, 1, 0, 0);
        await StopAsync(camera);
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => MoveAsync(camera, 1, 0, 1));

        // Assert
        Assert.Equal(PanAndTilt, await GetCapabilitiesAsync(camera));
        Assert.Equal("The camera cannot zoom.", failure.Message);
        AssertBody(CreateMove("main", """<PanTilt x="1" y="0" xmlns="http://www.onvif.org/ver10/schema"/>"""), server.ReceivedRequests[3]);
        AssertBody(CreateStop("main", "true", "false"), server.ReceivedRequests[4]);
        Assert.Equal(5, server.ReceivedRequests.Count);
    }

    [Fact]
    public async Task WhenCameraOnlyZooms_ThenPanAndTiltAreNotSentAndRefused()
    {
        // Arrange
        await using var server = CreateServer(Profile("main", Zoom));
        var camera = await StartAsync(server);

        // Act
        await MoveAsync(camera, 0, 0, -1);
        await StopAsync(camera);
        var pan = await Assert.ThrowsAsync<InvalidOperationException>(() => MoveAsync(camera, 0.1, 0, 0));
        var tilt = await Assert.ThrowsAsync<InvalidOperationException>(() => MoveAsync(camera, 0, 0.1, 0));

        // Assert
        Assert.Equal(Zoom, await GetCapabilitiesAsync(camera));
        Assert.Equal(("The camera cannot pan.", "The camera cannot tilt."), (pan.Message, tilt.Message));
        AssertBody(CreateMove("main", """<Zoom x="-1" xmlns="http://www.onvif.org/ver10/schema"/>"""), server.ReceivedRequests[3]);
        AssertBody(CreateStop("main", "false", "true"), server.ReceivedRequests[4]);
        Assert.Equal(5, server.ReceivedRequests.Count);
    }

    [Theory]
    [InlineData("fixed")]
    [InlineData("withoutSpeeds")]
    [InlineData("withoutService")]
    public async Task WhenCameraCannotMove_ThenItRefusesWithAMessageAndIsAskedOnce(string kind)
    {
        // Arrange
        await using var server = new TestOnvifServer
        {
            Profiles = [Profile("main", kind switch { "fixed" => null, "withoutSpeeds" => Nothing, _ => Everything })],
            MovementAddress = kind == "withoutService" ? "" : null
        };
        var camera = await StartAsync(server);

        // Act
        var capabilities = await GetCapabilitiesAsync(camera);
        var requestCount = server.ReceivedRequests.Count;
        var move = await Assert.ThrowsAsync<InvalidOperationException>(() => MoveAsync(camera, 0, 0, 0));
        var stop = await Assert.ThrowsAsync<InvalidOperationException>(() => StopAsync(camera));

        // Assert
        Assert.Equal(Nothing, capabilities);
        Assert.Equal((NotOffered, NotOffered), (move.Message, stop.Message));
        Assert.Equal(requestCount, server.ReceivedRequests.Count);
    }

    [Theory]
    [InlineData(1.01, 0, 0, "pan")]
    [InlineData(0, -1.01, 0, "tilt")]
    [InlineData(0, 0, double.PositiveInfinity, "zoom")]
    [InlineData(double.NaN, 0, 0, "pan")]
    public async Task WhenSpeedIsOutOfRange_ThenMoveThrowsWithoutARequest(double pan, double tilt, double zoom, string parameter)
    {
        // Arrange
        await using var server = CreateServer(Profile("main", Everything));
        var camera = await StartAsync(server);

        // Act
        var failure = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => MoveAsync(camera, pan, tilt, zoom));

        // Assert
        Assert.Equal(parameter, failure.ParamName);
        Assert.Empty(server.ReceivedRequests);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(65536)]
    public async Task WhenOnvifPortIsMissingOrInvalid_ThenNothingCanMove(int? port)
    {
        // Arrange
        var camera = CreateCamera(port);
        await camera.StartAsync(CancellationToken.None);

        // Act
        var capabilities = await GetCapabilitiesAsync(camera);
        var move = await Assert.ThrowsAsync<InvalidOperationException>(() => MoveAsync(camera, 1, 0, 0));
        var stop = await Assert.ThrowsAsync<InvalidOperationException>(() => StopAsync(camera));

        // Assert
        Assert.Equal(Nothing, capabilities);
        Assert.Equal("The camera has no valid ONVIF port.", move.Message);
        Assert.Equal(move.Message, stop.Message);
    }

    [Fact]
    public void WhenOnvifPortIsSet_ThenMovingIsEnabled()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry();
        var camera = CreateCamera(null);
        _ = new TestHome(context) { Camera = camera };
        var before = GetIsEnabled();

        // Act
        camera.OnvifPort = 2020;

        // Assert
        Assert.Equal([false, false], before);
        Assert.Equal([true, true], GetIsEnabled());

        object?[] GetIsEnabled() =>
        [
            .. camera.TryGetRegisteredSubject()!.Properties
                .Where(property => property.Name is nameof(RtspCamera.Move_IsEnabled) or nameof(RtspCamera.StopMovement_IsEnabled))
                .Select(property => property.GetValue())
        ];
    }

    [Fact]
    public async Task WhenCameraIsNotStarted_ThenMovingThrows()
    {
        // Arrange
        await using var server = CreateServer(Profile("main", Everything));
        var camera = CreateCamera(server.Port);

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() => GetCapabilitiesAsync(camera));
        await Assert.ThrowsAsync<InvalidOperationException>(() => MoveAsync(camera, 1, 0, 0));
        await Assert.ThrowsAsync<InvalidOperationException>(() => StopAsync(camera));
        Assert.Empty(server.ReceivedRequests);
    }

    [Fact]
    public async Task WhenCapabilitiesAreReadAtTheSameTime_ThenCameraIsAskedOnceUntilItsConfigurationChanges()
    {
        // Arrange
        await using var server = CreateServer(Profile("main", Everything));
        var camera = await StartAsync(server);

        // Act
        var capabilities = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => GetCapabilitiesAsync(camera)));
        var requestCount = server.ReceivedRequests.Count;
        await camera.ApplyConfigurationAsync(CancellationToken.None);
        await GetCapabilitiesAsync(camera);

        // Assert
        Assert.All(capabilities, result => Assert.Equal(Everything, result));
        Assert.Equal((3, 6), (requestCount, server.ReceivedRequests.Count));
    }

    [Fact]
    public async Task WhenReadingTheCapabilitiesFails_ThenTheNextCallReadsThemAgain()
    {
        // Arrange
        var fails = true;
        await using var server = CreateServer(
            action => fails && action == "GetProfiles" ? TestOnvifServer.CreateFault("Busy") : null, Profile("main", Everything));
        var camera = await StartAsync(server);

        // Act
        var failure = await Assert.ThrowsAsync<CameraException>(() => GetCapabilitiesAsync(camera));
        fails = false;
        var capabilities = await GetCapabilitiesAsync(camera);

        // Assert
        Assert.Equal(GetMessage(server, "answered with error 400."), failure.Message);
        Assert.Equal(Everything, capabilities);
    }

    [Fact]
    public async Task WhenOneCallerOfTheCapabilitiesLeaves_ThenTheReadingGoesOnForTheOthers()
    {
        // Arrange
        var answers = new TaskCompletionSource();
        await using var server = CreateHeldServer("GetProfiles", answers);
        var camera = await StartAsync(server);
        using var cancellation = new CancellationTokenSource();
        var canceled = GetCapabilitiesAsync(camera, cancellation.Token);
        var other = GetCapabilitiesAsync(camera);

        // Act
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => canceled);
        answers.SetResult();

        // Assert
        Assert.Equal(Everything, await other);
        Assert.Equal(3, server.ReceivedRequests.Count);
    }

    [Fact]
    public async Task WhenCameraIsStoppedWhileMovesAreSent_ThenTheStopIsTheLastRequest()
    {
        // Arrange
        var answers = new TaskCompletionSource();
        await using var server = CreateHeldServer("ContinuousMove", answers);
        var camera = await StartAsync(server);
        var sent = MoveAsync(camera, 1, 0, 0);
        await WaitForRequestAsync(server, "ContinuousMove");
        var waiting = MoveAsync(camera, -1, 0, 0);

        // Act
        var stopping = StopAsync(camera);

        // Assert
        await Assert.ThrowsAsync<TimeoutException>(() => WaitForRequestAsync(server, "Stop", TimeSpan.FromMilliseconds(300)));
        answers.SetResult();
        await Task.WhenAll(sent, waiting, stopping);
        Assert.Equal(["ContinuousMove", "Stop"], server.ReceivedRequests.Skip(3).Select(request => request.Action));
    }

    [Fact]
    public async Task WhenSeveralMovesWait_ThenOnlyTheLatestIsSent()
    {
        // Arrange
        var answers = new TaskCompletionSource();
        await using var server = CreateHeldServer("ContinuousMove", answers);
        var camera = await StartAsync(server);
        var first = MoveAsync(camera, 0.1, 0, 0);
        await WaitForRequestAsync(server, "ContinuousMove");

        // Act
        var second = MoveAsync(camera, 0.2, 0, 0);
        var third = MoveAsync(camera, 0.3, 0, 0);
        answers.SetResult();
        await Task.WhenAll(first, second, third);

        // Assert
        var moves = server.ReceivedRequests.Skip(3).ToArray();
        Assert.Equal(2, moves.Length);
        Assert.Contains("x=\"0.3\"", moves[1].Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenSeveralStopsWaitBeforeAMove_ThenOnlyTheMoveIsSentAfterwards()
    {
        // Arrange
        var answers = new TaskCompletionSource();
        await using var server = CreateHeldServer("Stop", answers);
        var camera = await StartAsync(server);
        var first = StopAsync(camera);
        await WaitForRequestAsync(server, "Stop");

        // Act
        var waiting = new[] { StopAsync(camera), StopAsync(camera), MoveAsync(camera, 1, 0, 0) };
        answers.SetResult();
        await Task.WhenAll([first, .. waiting]);

        // Assert
        Assert.Equal(["Stop", "ContinuousMove"], server.ReceivedRequests.Skip(3).Select(request => request.Action));
    }

    [Fact]
    public async Task WhenCallerOfAMoveCancels_ThenCameraIsStoppedAfterTheMove()
    {
        // Arrange
        var answers = new TaskCompletionSource();
        await using var server = CreateHeldServer("ContinuousMove", answers);
        var camera = await StartAsync(server);
        using var cancellation = new CancellationTokenSource();
        var move = MoveAsync(camera, 1, 0, 0, cancellation.Token);
        await WaitForRequestAsync(server, "ContinuousMove");

        // Act
        await cancellation.CancelAsync();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => move);
        answers.SetResult();
        await WaitForRequestAsync(server, "Stop");
        Assert.Equal(["ContinuousMove", "Stop"], server.ReceivedRequests.Skip(3).Select(request => request.Action));
    }

    [Fact]
    public async Task WhenCallerOfAReplacedMoveCancels_ThenTheNewerMoveIsSentAndNotStopped()
    {
        // Arrange
        var answers = new TaskCompletionSource();
        await using var server = CreateHeldServer("ContinuousMove", answers);
        var camera = await StartAsync(server);
        using var cancellation = new CancellationTokenSource();
        var replaced = MoveAsync(camera, 1, 0, 0, cancellation.Token);
        await WaitForRequestAsync(server, "ContinuousMove");
        var newer = MoveAsync(camera, -1, 0, 0);

        // Act
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => replaced);
        answers.SetResult();
        await newer;

        // Assert
        await MoveAsync(camera, 0.5, 0, 0); // Takes its turn after a stop that was started before
        Assert.Equal(["ContinuousMove", "ContinuousMove", "ContinuousMove"], server.ReceivedRequests.Skip(3).Select(request => request.Action));
        Assert.Contains("x=\"-1\"", server.ReceivedRequests[4].Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenAWaitingMoveIsCanceled_ThenItIsNotSentAndCameraIsStopped()
    {
        // Arrange
        var answers = new TaskCompletionSource();
        await using var server = CreateHeldServer("ContinuousMove", answers);
        var camera = await StartAsync(server);
        using var cancellation = new CancellationTokenSource();
        var sent = MoveAsync(camera, 1, 0, 0);
        await WaitForRequestAsync(server, "ContinuousMove");
        var waiting = MoveAsync(camera, -1, 0, 0, cancellation.Token);

        // Act
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        answers.SetResult();
        await sent;

        // Assert
        await WaitForRequestAsync(server, "Stop");
        Assert.Equal(["ContinuousMove", "Stop"], server.ReceivedRequests.Skip(3).Select(request => request.Action));
    }

    [Fact]
    public async Task WhenAWaitingMoveGetsItsTurnWhileItIsCanceled_ThenItEndsAsCanceledAndCameraIsStopped()
    {
        // Arrange
        var answers = new TaskCompletionSource();
        await using var server = CreateHeldServer("ContinuousMove", answers);
        var camera = await StartAsync(server);
        using var cancellation = new CancellationTokenSource();
        var sent = MoveAsync(camera, 1, 0, 0);
        await WaitForRequestAsync(server, "ContinuousMove");
        var waiting = MoveAsync(camera, -1, 0, 0, cancellation.Token);

        // The callback that was registered last runs first, so the call does not know yet that its token is canceled.
        await using var registration = cancellation.Token.Register(() =>
        {
            answers.SetResult();
            Task.WhenAny(waiting).Wait(TestTimeouts.Default);
        });

        // Act
        await cancellation.CancelAsync();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        await sent;
        await WaitForRequestAsync(server, "Stop");
        Assert.Equal(["ContinuousMove", "Stop"], server.ReceivedRequests.Skip(3).Select(request => request.Action));
    }

    [Fact]
    public async Task WhenCameraIsMovedBeforeTheStopOfACanceledMoveIsSent_ThenThatStopIsNotSent()
    {
        // Arrange
        var answers = new TaskCompletionSource();
        await using var server = CreateHeldServer("ContinuousMove", answers);
        var camera = await StartAsync(server);
        using var cancellation = new CancellationTokenSource();
        var canceled = MoveAsync(camera, 1, 0, 0, cancellation.Token);
        await WaitForRequestAsync(server, "ContinuousMove");
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => canceled); // Its stop waits for the answer now

        // Act
        var newMove = MoveAsync(camera, -1, 0, 0);
        answers.SetResult();
        await newMove;

        // Assert
        await MoveAsync(camera, 0.5, 0, 0); // Takes its turn after a stop that was started before
        Assert.Equal(["ContinuousMove", "ContinuousMove", "ContinuousMove"], server.ReceivedRequests.Skip(3).Select(request => request.Action));
    }

    [Fact]
    public async Task WhenDirectionChangesRightAfterCanceling_ThenTheNewMoveIsTheLastRequest()
    {
        // Arrange
        var answers = new TaskCompletionSource();
        await using var server = CreateHeldServer("ContinuousMove", answers);
        var camera = await StartAsync(server);
        using var cancellation = new CancellationTokenSource();
        var canceled = MoveAsync(camera, 1, 0, 0, cancellation.Token);
        await WaitForRequestAsync(server, "ContinuousMove");

        // Act
        var newMove = CancelAndMove();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => canceled);
        answers.SetResult();
        await newMove;

        // Assert
        Assert.Contains("x=\"-1\"", server.ReceivedRequests[^1].Text, StringComparison.Ordinal);

        // In a context like the one of Blazor, where the canceled move continues only after the new one was called.
        Task CancelAndMove()
        {
            var context = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(new OwnSynchronizationContext());
            try
            {
                cancellation.Cancel();
                return MoveAsync(camera, -1, 0, 0);
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(context);
            }
        }
    }

    [Fact]
    public async Task WhenMovesOverlapWithAWrongPassword_ThenTheLoginIsTriedOnce()
    {
        // Arrange
        var answers = new TaskCompletionSource();
        await using var server = CreateHeldServer("GetSystemDateAndTime", answers);
        var camera = CreateCamera(server.Port);
        camera.Password = "wrong-password";
        await camera.StartAsync(CancellationToken.None);

        // Act
        var moves = Enumerable.Range(0, 10).Select(_ => MoveAsync(camera, 1, 0, 0)).ToArray();
        answers.SetResult();
        var failures = await Task.WhenAll(moves.Select(move => Record.ExceptionAsync(() => move)));

        // Assert
        Assert.Equal(GetMessage(server, "refused the login."), failures[^1]?.Message);
        Assert.Equal(["GetSystemDateAndTime", "GetCapabilities"], server.ReceivedRequests.Select(request => request.Action));
    }

    [Fact]
    public async Task WhenMoveIsCanceledBeforeItStarts_ThenNothingIsSent()
    {
        // Arrange
        await using var server = CreateServer(Profile("main", Everything));
        var camera = await StartAsync(server);

        // Act
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => MoveAsync(camera, 1, 0, 0, new CancellationToken(true)));

        // Assert
        await StopAsync(camera); // Takes its turn after anything that was started before
        Assert.Equal(["GetSystemDateAndTime", "GetCapabilities", "GetProfiles", "Stop"], server.ReceivedRequests.Select(request => request.Action));
    }

    [Fact]
    public async Task WhenCallerOfAStopCancels_ThenTheStopIsStillSent()
    {
        // Arrange
        await using var server = CreateServer(Profile("main", Everything));
        var camera = await StartAsync(server);

        // Act
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => StopAsync(camera, new CancellationToken(true)));

        // Assert
        await WaitForRequestAsync(server, "Stop");
    }

    [Fact]
    public async Task WhenCameraSubjectIsStoppedDuringAMove_ThenTheMoveEndsWithAMessage()
    {
        // Arrange
        var answers = new TaskCompletionSource();
        await using var server = CreateHeldServer("ContinuousMove", answers);
        var camera = await StartAsync(server);
        var move = MoveAsync(camera, 1, 0, 0);
        await WaitForRequestAsync(server, "ContinuousMove");

        // Act
        await camera.StopAsync(CancellationToken.None);

        // Assert
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => move);
        Assert.Equal("The camera was stopped or its settings were changed.", failure.Message);
        answers.SetResult();
    }

    [Fact]
    public async Task WhenTheClockOfTheCameraIsSetBetweenMoves_ThenTheLoginStillWorks()
    {
        // Arrange
        await using var server = CreateServer(Profile("main", Everything));
        var camera = await StartAsync(server);
        await MoveAsync(camera, 1, 0, 0);
        server.ClockOffset = TimeSpan.FromHours(5);

        // Act
        await MoveAsync(camera, 1, 0, 0);

        // Assert
        Assert.Equal(
            ["ContinuousMove", "ContinuousMove", "GetSystemDateAndTime", "ContinuousMove"],
            server.ReceivedRequests.Skip(3).Select(request => request.Action));
    }

    [Fact]
    public async Task WhenLoginIsWrong_ThenTheMessageSaysSoWithoutTheLoginAndItIsTriedOnce()
    {
        // Arrange
        await using var server = CreateServer(Profile("main", Everything));
        var camera = CreateCamera(server.Port);
        camera.Password = "wrong-password";
        await camera.StartAsync(CancellationToken.None);

        // Act
        var failure = await Assert.ThrowsAsync<CameraException>(() => MoveAsync(camera, 1, 0, 0));

        // Assert
        Assert.Equal(GetMessage(server, "refused the login."), failure.Message);
        Assert.All([Username, "wrong-password", "stream1"], secret => Assert.DoesNotContain(secret, failure.ToString(), StringComparison.Ordinal));
        Assert.Equal(["GetSystemDateAndTime", "GetCapabilities"], server.ReceivedRequests.Select(request => request.Action));
    }

    [Fact]
    public async Task WhenUserMayNotMoveTheCamera_ThenEachMoveTriesTheLoginOnce()
    {
        // Arrange
        await using var server = CreateServer(
            action => action == "ContinuousMove" ? TestOnvifServer.CreateFault("NotAuthorized") : null, Profile("main", Everything));
        var camera = await StartAsync(server);

        // Act
        var first = await Assert.ThrowsAsync<CameraException>(() => MoveAsync(camera, 1, 0, 0));
        var second = await Assert.ThrowsAsync<CameraException>(() => MoveAsync(camera, 1, 0, 0));

        // Assert
        Assert.Equal(GetMessage(server, "refused the login."), first.Message);
        Assert.Equal(first.Message, second.Message);
        Assert.Equal(2, server.ReceivedRequests.Count(request => request.Action == "ContinuousMove"));
    }

    [Theory]
    [InlineData("stream1", "main")] // The profile of the stream
    [InlineData("stream2", "other")] // Another profile of the same lens, because the one of the stream has no movement
    [InlineData("stream4", null)] // A lens that does not move, next to one that does
    public async Task WhenCameraHasSeveralLenses_ThenTheOneOfTheStreamIsMoved(string stream, string? token)
    {
        // Arrange
        await using var server = CreateServer(
            Profile("first", Everything, "stream5", "lens1"),
            Profile("main", Everything, "stream1", "lens1"),
            Profile("still", null, "stream2", "lens2"),
            Profile("other", Everything, "stream3", "lens2"),
            Profile("fixed", null, "stream4", "lens3"));
        var camera = CreateCamera(server.Port);
        camera.StreamUrl = $"rtsp://127.0.0.1:554/{stream}";
        await camera.StartAsync(CancellationToken.None);

        // Act
        var capabilities = await GetCapabilitiesAsync(camera);

        // Assert
        Assert.Equal(token is null ? Nothing : Everything, capabilities);
        if (token is not null)
        {
            await StopAsync(camera);
            AssertBody(CreateStop(token, "true", "true"), server.ReceivedRequests[^1]);
        }
    }

    [Fact]
    public async Task WhenCameraHasSeveralLensesAndNoneIsKnownForTheStream_ThenTheMessageSaysSo()
    {
        // Arrange
        await using var server = CreateServer(Profile("main", Everything, "stream2", "lens1"), Profile("other", Everything, "stream3", "lens2"));
        var camera = await StartAsync(server);

        // Act
        var failure = await Assert.ThrowsAsync<CameraException>(() => MoveAsync(camera, 1, 0, 0));

        // Assert
        Assert.Equal(GetMessage(server, "has several video sources and does not name the configured stream address, so it is not known what to move."), failure.Message);
        Assert.DoesNotContain(server.ReceivedRequests, request => request.Action == "ContinuousMove");
    }

    [Fact]
    public async Task WhenTheMovementServiceHasNoUsableAddress_ThenTheMessageSaysSo()
    {
        // Arrange
        await using var server = new TestOnvifServer { Profiles = [Profile("main", Everything)], MovementAddress = "ftp://127.0.0.1/onvif/ptz_service" };
        var camera = await StartAsync(server);

        // Act
        var failure = await Assert.ThrowsAsync<CameraException>(() => MoveAsync(camera, 1, 0, 0));

        // Assert
        Assert.Equal(GetMessage(server, "sent an address that cannot be used."), failure.Message);
    }

    private static TestOnvifServer CreateServer(params TestOnvifServer.Profile[] profiles) => CreateServer(null, profiles);

    private static TestOnvifServer CreateServer(Func<string, TestOnvifServer.Answer?>? answerInstead, params TestOnvifServer.Profile[] profiles) =>
        new() { Username = Username, Password = Password, Profiles = profiles, AnswerInstead = answerInstead };

    /// <summary>A camera that receives every request and answers one action only after the source is completed.</summary>
    private static TestOnvifServer CreateHeldServer(string heldAction, TaskCompletionSource answers) => new()
    {
        Profiles = [Profile("main", Everything)],
        Username = Username,
        Password = Password,
        AnswersAfter = action => action == heldAction ? answers.Task.WaitAsync(TestTimeouts.Default) : Task.CompletedTask
    };

    private static TestOnvifServer.Profile Profile(
        string token, CameraMovementCapabilities? movement, string stream = "stream1", string videoSource = "lens1") =>
        new(token, "H264", 1280, 720, $"rtsp://{TestOnvifServer.AnnouncedHost}/{stream}", movement, videoSource);

    private static RtspCamera CreateCamera(int? onvifPort) => new(NullLogger<RtspCamera>.Instance)
    {
        StreamUrl = "rtsp://127.0.0.1:554/stream1",
        Username = Username,
        Password = Password,
        OnvifPort = onvifPort
    };

    private static async Task<RtspCamera> StartAsync(TestOnvifServer server)
    {
        var camera = CreateCamera(server.Port);
        await camera.StartAsync(CancellationToken.None);
        return camera;
    }

    private static Task<CameraMovementCapabilities> GetCapabilitiesAsync(ICameraMovementController camera, CancellationToken cancellationToken = default) =>
        camera.GetMovementCapabilitiesAsync(cancellationToken).WaitAsync(TestTimeouts.Default, CancellationToken.None);

    private static Task MoveAsync(ICameraMovementController camera, double pan, double tilt, double zoom, CancellationToken cancellationToken = default) =>
        camera.MoveAsync(pan, tilt, zoom, cancellationToken).WaitAsync(TestTimeouts.Default, CancellationToken.None);

    private static Task StopAsync(ICameraMovementController camera, CancellationToken cancellationToken = default) =>
        camera.StopMovementAsync(cancellationToken).WaitAsync(TestTimeouts.Default, CancellationToken.None);

    private static Task WaitForRequestAsync(TestOnvifServer server, string action, TimeSpan? timeout = null) =>
        AsyncTestHelpers.WaitUntilAsync(() => server.ReceivedRequests.Any(request => request.Action == action), timeout);

    private static string CreateMove(string token, string velocity) =>
        $"""<ContinuousMove xmlns="http://www.onvif.org/ver20/ptz/wsdl"><ProfileToken>{token}</ProfileToken><Velocity>{velocity}</Velocity><Timeout>PT2S</Timeout></ContinuousMove>""";

    private static string CreateStop(string token, string panTilt, string zoom) =>
        $"""<Stop xmlns="http://www.onvif.org/ver20/ptz/wsdl"><ProfileToken>{token}</ProfileToken><PanTilt>{panTilt}</PanTilt><Zoom>{zoom}</Zoom></Stop>""";

    [AssertionMethod]
    private static void AssertBody(string expected, TestOnvifServer.Request request)
    {
        Assert.Equal("/onvif/ptz_service", request.Path);
        var body = XDocument.Parse(request.Text).Descendants().Single(element => element.Name.LocalName == "Body").Elements().Single();
        Assert.Equal(XElement.Parse(expected).ToString(), body.ToString());
    }

    /// <summary>Differs from the default one, so code that leaves it does not continue inside the call that completes its task.</summary>
    private sealed class OwnSynchronizationContext : SynchronizationContext;

    private static string GetMessage(TestOnvifServer server, string problem) => $"The camera at 127.0.0.1:{server.Port} {problem}";
}
