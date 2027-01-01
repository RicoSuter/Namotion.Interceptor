using System.Globalization;
using System.Net;
using System.Xml.Linq;
using HomeBlaze.Cameras.Abstractions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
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

    private const string MissingPortHint = "If this camera can be moved, enter its ONVIF port in its settings and open this view again.";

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
            await MoveAsync(camera, 0.5m, -1, 0);
            await MoveAsync(camera, 0, 0, 0.25m);
            await StopAsync(camera);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }

        // Assert
        Assert.Equal(
            ["GetSystemDateAndTime", "GetCapabilities", "GetProfiles", "ContinuousMove", "ContinuousMove", "Stop"],
            GetRequests(server).Select(request => request.Action));
        AssertBody(CreateMove("main&amp;&lt;1&gt;", """<PanTilt x="0.5" y="-1" xmlns="http://www.onvif.org/ver10/schema"/><Zoom x="0" xmlns="http://www.onvif.org/ver10/schema"/>"""), GetRequests(server)[3]);
        AssertBody(CreateMove("main&amp;&lt;1&gt;", """<PanTilt x="0" y="0" xmlns="http://www.onvif.org/ver10/schema"/><Zoom x="0.25" xmlns="http://www.onvif.org/ver10/schema"/>"""), GetRequests(server)[4]);
        AssertBody(CreateStop("main&amp;&lt;1&gt;", "true", "true"), GetRequests(server)[5]);
        Assert.All(GetRequests(server), request => Assert.DoesNotContain(Password, request.Text, StringComparison.Ordinal));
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
        AssertBody(CreateMove("main", """<PanTilt x="1" y="0" xmlns="http://www.onvif.org/ver10/schema"/>"""), GetRequests(server)[3]);
        AssertBody(CreateStop("main", "true", "false"), GetRequests(server)[4]);
        Assert.Equal(5, GetRequests(server).Length);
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
        var pan = await Assert.ThrowsAsync<InvalidOperationException>(() => MoveAsync(camera, 0.1m, 0, 0));
        var tilt = await Assert.ThrowsAsync<InvalidOperationException>(() => MoveAsync(camera, 0, 0.1m, 0));

        // Assert
        Assert.Equal(Zoom, await GetCapabilitiesAsync(camera));
        Assert.Equal(("The camera cannot pan.", "The camera cannot tilt."), (pan.Message, tilt.Message));
        AssertBody(CreateMove("main", """<Zoom x="-1" xmlns="http://www.onvif.org/ver10/schema"/>"""), GetRequests(server)[3]);
        AssertBody(CreateStop("main", "false", "true"), GetRequests(server)[4]);
        Assert.Equal(5, GetRequests(server).Length);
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
        var requestCount = GetRequests(server).Length;
        var move = await Assert.ThrowsAsync<InvalidOperationException>(() => MoveAsync(camera, 0, 0, 0));
        var stop = await Assert.ThrowsAsync<InvalidOperationException>(() => StopAsync(camera));

        // Assert
        Assert.Equal(Nothing, capabilities);
        Assert.Equal((NotOffered, NotOffered), (move.Message, stop.Message));
        Assert.Equal(requestCount, GetRequests(server).Length);
    }

    [Theory]
    [InlineData(1.01, 0, 0, "Pan")]
    [InlineData(0, -1.01, 0, "Tilt")]
    [InlineData(0, 0, 1.01, "Zoom")]
    public async Task WhenSpeedIsOutOfRange_ThenMoveThrowsWithoutARequest(double pan, double tilt, double zoom, string name)
    {
        // Arrange
        await using var server = CreateServer(Profile("main", Everything));
        var camera = await StartAsync(server);

        // Act
        var failure = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => MoveAsync(camera, (decimal)pan, (decimal)tilt, (decimal)zoom));

        // Assert
        Assert.Equal($"{name} must be from -100 % to 100 %.", failure.Message);
        Assert.Equal(0, CountRequests(server, "ContinuousMove"));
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
        Assert.Equal(Nothing with { Hint = port is null ? MissingPortHint : null }, capabilities);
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
        Assert.Equal([false, false, false], before);
        Assert.Equal([true, true, true], GetIsEnabled());

        object?[] GetIsEnabled() =>
        [
            .. camera.TryGetRegisteredSubject()!.Properties
                .Where(property => property.Name is nameof(RtspCamera.Move_IsEnabled) or nameof(RtspCamera.StopMovement_IsEnabled) or nameof(RtspCamera.MoveToPosition_IsEnabled))
                .Select(property => property.GetValue())
        ];
    }

    [Fact]
    public async Task WhenOnvifPortIsMissingAndCameraIsNotStarted_ThenTheCapabilitiesSayWhatToDo()
    {
        // Arrange
        var camera = CreateCamera(onvifPort: null);

        // Act
        var capabilities = await GetCapabilitiesAsync(camera);

        // Assert
        Assert.Equal(Nothing with { Hint = MissingPortHint }, capabilities);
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
        Assert.Empty(GetRequests(server));
    }

    [Fact]
    public async Task WhenCapabilitiesAreReadAtTheSameTime_ThenCameraIsAskedOnceUntilItsConfigurationChanges()
    {
        // Arrange
        await using var server = CreateServer(Profile("main", Everything));
        var camera = await StartAsync(server);

        // Act
        var capabilities = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => GetCapabilitiesAsync(camera)));
        var requestCount = GetRequests(server).Length;
        await camera.ApplyConfigurationAsync(CancellationToken.None);
        await GetCapabilitiesAsync(camera);

        // Assert
        Assert.All(capabilities, result => Assert.Equal(Everything, result));
        Assert.Equal((3, 6), (requestCount, GetRequests(server).Length));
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
        Assert.Equal(3, GetRequests(server).Length);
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
        Assert.Equal(["ContinuousMove", "Stop"], GetRequests(server).Skip(3).Select(request => request.Action));
    }

    [Fact]
    public async Task WhenSeveralMovesWait_ThenOnlyTheLatestIsSent()
    {
        // Arrange
        var answers = new TaskCompletionSource();
        await using var server = CreateHeldServer("ContinuousMove", answers);
        var camera = await StartAsync(server);
        var first = MoveAsync(camera, 0.1m, 0, 0);
        await WaitForRequestAsync(server, "ContinuousMove");

        // Act
        var second = MoveAsync(camera, 0.2m, 0, 0);
        var third = MoveAsync(camera, 0.3m, 0, 0);
        answers.SetResult();
        await Task.WhenAll(first, second, third);

        // Assert
        var moves = GetRequests(server).Skip(3).ToArray();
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
        Assert.Equal(["Stop", "ContinuousMove"], GetRequests(server).Skip(3).Select(request => request.Action));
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
        Assert.Equal(["ContinuousMove", "Stop"], GetRequests(server).Skip(3).Select(request => request.Action));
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
        await MoveAsync(camera, 0.5m, 0, 0); // Takes its turn after a stop that was started before
        Assert.Equal(["ContinuousMove", "ContinuousMove", "ContinuousMove"], GetRequests(server).Skip(3).Select(request => request.Action));
        Assert.Contains("x=\"-1\"", GetRequests(server)[4].Text, StringComparison.Ordinal);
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
        Assert.Equal(["ContinuousMove", "Stop"], GetRequests(server).Skip(3).Select(request => request.Action));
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
        Assert.Equal(["ContinuousMove", "Stop"], GetRequests(server).Skip(3).Select(request => request.Action));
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
        await MoveAsync(camera, 0.5m, 0, 0); // Takes its turn after a stop that was started before
        Assert.Equal(["ContinuousMove", "ContinuousMove", "ContinuousMove"], GetRequests(server).Skip(3).Select(request => request.Action));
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
        Assert.Contains("x=\"-1\"", GetRequests(server)[^1].Text, StringComparison.Ordinal);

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
        Assert.Equal(["GetSystemDateAndTime", "GetCapabilities"], GetRequests(server).Select(request => request.Action));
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
        Assert.Equal(["GetSystemDateAndTime", "GetCapabilities", "GetProfiles", "Stop"], GetRequests(server).Select(request => request.Action));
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
            GetRequests(server).Skip(3).Select(request => request.Action));
    }

    [Fact]
    public async Task WhenLoginIsRefused_ThenItIsTriedAgainOnlyAfterOneMinute()
    {
        // Arrange
        await using var server = CreateServer(Profile("main", Everything));
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var camera = CreateCamera(server.Port, clock);
        camera.Password = "wrong-password";
        await camera.StartAsync(CancellationToken.None);

        // Act
        var failures = new List<CameraException>
        {
            await Assert.ThrowsAsync<CameraException>(() => MoveAsync(camera, 1, 0, 0)),
            await Assert.ThrowsAsync<CameraException>(() => MoveAsync(camera, 1, 0, 0)),
            await Assert.ThrowsAsync<CameraException>(() => StopAsync(camera))
        };
        Advance(server, clock, TimeSpan.FromSeconds(59.9));
        failures.Add(await Assert.ThrowsAsync<CameraException>(() => GetCapabilitiesAsync(camera)));
        var countBefore = CountRequests(server, "GetCapabilities");
        Advance(server, clock, TimeSpan.FromSeconds(0.1));
        failures.Add(await Assert.ThrowsAsync<CameraException>(() => MoveAsync(camera, 1, 0, 0)));
        failures.Add(await Assert.ThrowsAsync<CameraException>(() => MoveAsync(camera, 1, 0, 0)));

        // Assert
        Assert.All(failures, failure => Assert.Equal(GetMessage(server, "refused the login."), failure.Message));
        Assert.All([Username, "wrong-password", "stream1"], secret => Assert.DoesNotContain(secret, failures[0].ToString(), StringComparison.Ordinal));
        Assert.Equal((1, 2), (countBefore, CountRequests(server, "GetCapabilities")));
    }

    [Fact]
    public async Task WhenPasswordIsCorrectedAfterARefusedLogin_ThenCameraMovesAtOnce()
    {
        // Arrange
        await using var server = CreateServer(Profile("main", Everything));
        var camera = CreateCamera(server.Port);
        camera.Password = "wrong-password";
        await camera.StartAsync(CancellationToken.None);
        await Assert.ThrowsAsync<CameraException>(() => MoveAsync(camera, 1, 0, 0));

        // Act
        camera.Password = Password;
        await camera.ApplyConfigurationAsync(CancellationToken.None);
        await MoveAsync(camera, 1, 0, 0);

        // Assert
        Assert.Equal(1, CountRequests(server, "ContinuousMove"));
    }

    [Fact]
    public async Task WhenUserMayNotMoveTheCamera_ThenNoCommandIsSentForOneMinute()
    {
        // Arrange
        await using var server = CreateServer(
            action => action == "ContinuousMove" ? TestOnvifServer.CreateFault("NotAuthorized") : null, Profile("main", Everything));
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var camera = CreateCamera(server.Port, clock);
        await camera.StartAsync(CancellationToken.None);

        // Act
        var first = await Assert.ThrowsAsync<CameraException>(() => MoveAsync(camera, 1, 0, 0));
        var second = await Assert.ThrowsAsync<CameraException>(() => MoveAsync(camera, 1, 0, 0));
        var stop = await Assert.ThrowsAsync<CameraException>(() => StopAsync(camera));
        var capabilities = await GetCapabilitiesAsync(camera);
        var moveCount = CountRequests(server, "ContinuousMove");
        var stopCount = CountRequests(server, "Stop");
        Advance(server, clock, TimeSpan.FromMinutes(1));
        await StopAsync(camera);

        // Assert
        Assert.Equal(GetMessage(server, "refused the login."), first.Message);
        Assert.Equal((first.Message, first.Message), (second.Message, stop.Message));
        Assert.Equal(Everything, capabilities);
        Assert.Equal((1, 0, 1), (moveCount, stopCount, CountRequests(server, "Stop")));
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
            AssertBody(CreateStop(token, "true", "true"), GetRequests(server)[^1]);
        }
    }

    [Fact]
    public async Task WhenCameraHasSeveralLensesAndNoneIsKnownForTheStream_ThenItRefusesWithAMessageAndIsAskedOnce()
    {
        // Arrange
        await using var server = CreateServer(Profile("main", Everything, "stream2", "lens1"), Profile("other", Everything, "stream3", "lens2"));
        var camera = await StartAsync(server);

        // Act
        var move = await Assert.ThrowsAsync<InvalidOperationException>(() => MoveAsync(camera, 1, 0, 0));
        var requestCount = GetRequests(server).Length;
        var stop = await Assert.ThrowsAsync<InvalidOperationException>(() => StopAsync(camera));
        var reading = await Assert.ThrowsAsync<InvalidOperationException>(() => GetCapabilitiesAsync(camera));

        // Assert
        Assert.Equal(GetMessage(server, "has several video sources and does not name the configured stream address, so it is not known what to move."), move.Message);
        Assert.Equal((move.Message, move.Message), (stop.Message, reading.Message));
        Assert.Equal(requestCount, GetRequests(server).Length);
        Assert.Equal(0, CountRequests(server, "ContinuousMove"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task WhenTheStreamAndAMovableProfileNameNoVideoSource_ThenTheyAreNotTakenAsTheSame(string? videoSource)
    {
        // Arrange
        await using var server = CreateServer(
            Profile("lens1", null, "stream2", "lens1"),
            Profile("lens2", null, "stream3", "lens2"),
            Profile("shown", null, "stream1", videoSource),
            Profile("unknown", Everything, "stream4", videoSource));
        var camera = await StartAsync(server);

        // Act
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => MoveAsync(camera, 1, 0, 0));

        // Assert
        Assert.Equal(NotOffered, failure.Message);
    }

    [Theory]
    [InlineData(2, 1)] // After the one of the stream, which ends the search
    [InlineData(1, 2)] // Before it
    public async Task WhenAnotherChannelOfARecorderIsOffline_ThenTheOneOfTheStreamIsMoved(int offline, int requestCount)
    {
        // Arrange
        var count = 0;
        await using var server = CreateServer(
            action => action == "GetStreamUri" && Interlocked.Increment(ref count) == offline ? TestOnvifServer.CreateFault("Offline") : null,
            Profile(offline == 1 ? "other" : "main", Everything, offline == 1 ? "stream2" : "stream1", "lens1"),
            Profile(offline == 1 ? "main" : "other", Everything, offline == 1 ? "stream1" : "stream2", "lens2"),
            Profile("last", Everything, "stream3", "lens3"));
        var camera = await StartAsync(server);

        // Act
        await StopAsync(camera);

        // Assert
        AssertBody(CreateStop("main", "true", "true"), GetRequests(server)[^1]);
        Assert.Equal(requestCount, CountRequests(server, "GetStreamUri"));
    }

    [Fact]
    public async Task WhenTheStreamIsNotFoundAndChannelsAreOffline_ThenTheFirstFailureIsReportedAndTheNextCallReadsAgain()
    {
        // Arrange
        var count = 0;
        var answers = new TaskCompletionSource(); // The start reads as well, which must not end before the first call
        await using var server = new TestOnvifServer
        {
            Profiles = [Profile("main", Everything, "stream1", "lens1"), Profile("other", Everything, "stream2", "lens2"), Profile("last", Everything, "stream3", "lens3")],
            AnswerInstead = action => action != "GetStreamUri" ? null : Interlocked.Increment(ref count) switch
            {
                1 => TestOnvifServer.CreateFault("Offline"),
                2 => TestOnvifServer.CreateFault("Offline", HttpStatusCode.InternalServerError),
                _ => null
            },
            AnswersAfter = action => action == "GetProfiles" ? answers.Task.WaitAsync(TestTimeouts.Default) : Task.CompletedTask
        };
        var camera = await StartAsync(server);

        // Act
        var stopping = StopAsync(camera);
        answers.SetResult();
        var failure = await Assert.ThrowsAsync<CameraException>(() => stopping);
        await StopAsync(camera);

        // Assert
        Assert.Equal(GetMessage(server, "answered with error 400."), failure.Message);
        AssertBody(CreateStop("main", "true", "true"), GetRequests(server)[^1]);
    }

    [Fact]
    public async Task WhenTheLoginIsRefusedForAStreamAddress_ThenNoOtherOneIsAskedFor()
    {
        // Arrange
        await using var server = CreateServer(
            action => action == "GetStreamUri" ? TestOnvifServer.CreateFault("NotAuthorized") : null,
            Profile("other", Everything, "stream2", "lens1"), Profile("main", Everything, "stream1", "lens2"));
        var camera = await StartAsync(server);

        // Act
        var failure = await Assert.ThrowsAsync<CameraException>(() => MoveAsync(camera, 1, 0, 0));

        // Assert
        Assert.Equal(GetMessage(server, "refused the login."), failure.Message);
        Assert.Equal(1, CountRequests(server, "GetStreamUri"));
    }

    [Fact]
    public async Task WhenReadingHowTheCameraIsMovedTakesTooLong_ThenItEndsAfter30Seconds()
    {
        // Arrange
        var answers = new TaskCompletionSource();
        await using var server = new TestOnvifServer
        {
            Profiles = [.. Enumerable.Range(1, 8).Select(number => Profile($"profile{number}", Everything, $"stream{number}", $"lens{number}"))],
            AnswersAfter = action => action == "GetCapabilities" ? answers.Task.WaitAsync(TestTimeouts.Default) : Task.CompletedTask,
            Ignores = "GetStreamUri"
        };
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var camera = CreateCamera(server.Port, clock);
        await camera.StartAsync(CancellationToken.None);
        var move = MoveAsync(camera, 1, 0, 0);

        // Act: 5 seconds until the services are known, 10 for each of the first two addresses, and 5 are left for the third.
        await WaitForRequestAsync(server, "GetCapabilities");
        clock.Advance(TimeSpan.FromSeconds(5));
        answers.SetResult();
        await AsyncTestHelpers.WaitUntilAsync(() => CountRequests(server, "GetStreamUri") == 1);
        clock.Advance(TimeSpan.FromSeconds(10));
        await AsyncTestHelpers.WaitUntilAsync(() => CountRequests(server, "GetStreamUri") == 2);
        clock.Advance(TimeSpan.FromSeconds(10));
        await AsyncTestHelpers.WaitUntilAsync(() => CountRequests(server, "GetStreamUri") == 3);
        clock.Advance(TimeSpan.FromSeconds(4.9));
        var isWaiting = !move.IsCompleted;
        clock.Advance(TimeSpan.FromSeconds(0.1));

        // Assert
        Assert.True(isWaiting);
        var failure = await Assert.ThrowsAsync<CameraException>(() => move);
        Assert.Equal(GetMessage(server, "did not answer."), failure.Message);
        Assert.Equal(3, CountRequests(server, "GetStreamUri"));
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
        string token, CameraMovementCapabilities? movement, string stream = "stream1", string? videoSource = "lens1") =>
        new(token, "H264", 1280, 720, $"rtsp://{TestOnvifServer.AnnouncedHost}/{stream}", movement, videoSource);

    /// <summary>Without a clock, its time stands still. Otherwise it asks for its position after the test, when a server of another test can have its port.</summary>
    private static RtspCamera CreateCamera(int? onvifPort, TimeProvider? timeProvider = null) => new(NullLogger<RtspCamera>.Instance)
    {
        TimeProvider = timeProvider ?? new FakeTimeProvider(DateTimeOffset.UtcNow),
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

    private static Task MoveAsync(ICameraMovementController camera, decimal pan, decimal tilt, decimal zoom, CancellationToken cancellationToken = default) =>
        camera.MoveAsync(pan, tilt, zoom, cancellationToken).WaitAsync(TestTimeouts.Default, CancellationToken.None);

    private static Task StopAsync(ICameraMovementController camera, CancellationToken cancellationToken = default) =>
        camera.StopMovementAsync(cancellationToken).WaitAsync(TestTimeouts.Default, CancellationToken.None);

    private static Task WaitForRequestAsync(TestOnvifServer server, string action, TimeSpan? timeout = null) =>
        AsyncTestHelpers.WaitUntilAsync(() => GetRequests(server).Any(request => request.Action == action), timeout);

    /// <summary>All requests but the ones for the position, which is read in the meantime.</summary>
    private static TestOnvifServer.Request[] GetRequests(TestOnvifServer server) =>
        [.. server.ReceivedRequests.Where(request => request.Action != "GetStatus")];

    private static int CountRequests(TestOnvifServer server, string action) =>
        server.ReceivedRequests.Count(request => request.Action == action);

    /// <summary>Advances the clock of the camera as well, so that it accepts the time of a login.</summary>
    private static void Advance(TestOnvifServer server, FakeTimeProvider clock, TimeSpan time)
    {
        clock.Advance(time);
        server.ClockOffset += time;
    }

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
