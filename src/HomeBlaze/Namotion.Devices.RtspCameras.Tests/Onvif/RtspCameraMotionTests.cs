using System.Collections.Concurrent;
using System.Xml.Linq;
using HomeBlaze.Abstractions;
using HomeBlaze.Cameras.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.RtspCameras.Tests.Testing;
using Namotion.Interceptor;
using Namotion.Interceptor.Hosting;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Transactions;

namespace Namotion.Devices.RtspCameras.Tests.Onvif;

public class RtspCameraMotionTests
{
    private const string CellMotion = "tns1:RuleEngine/CellMotionDetector/Motion";
    private const string MotionAlarm = "tns1:VideoSource/MotionAlarm";
    private const string Pull = "PullMessages";
    private const string Subscribe = "CreatePullPointSubscription";

    private static readonly TestOnvifServer.Profile Profile = new(
        "main", "H264", 1280, 720, $"rtsp://{TestOnvifServer.AnnouncedHost}/stream1", new CameraMovementCapabilities { CanPan = true, CanTilt = true });

    private static readonly TimeSpan OneSecond = TimeSpan.FromSeconds(1);

    private readonly TimerRecordingTimeProvider _timeProvider = new();
    private readonly RecordingLogger<RtspCamera> _logger = new();

    [Theory]
    [InlineData(CellMotion, "IsMotion", "true", "false")]
    [InlineData(MotionAlarm, "State", "1", "0")]
    [InlineData("\n a:RuleEngine/a:CellMotionDetector/a:Motion\n ", "IsMotion", "true", "false")]
    public async Task WhenMotionStartsAndEnds_ThenItIsPresentInBetween(string topic, string name, string start, string end)
    {
        // Arrange
        await using var server = new TestOnvifServer();
        var camera = await StartAsync(server);
        var states = new List<bool?> { camera.IsPresent };

        // Act
        await NotifyAsync(server);
        states.Add(camera.IsPresent);
        await NotifyAsync(server, TestOnvifServer.CreateNotification(topic, name, start));
        states.Add(camera.IsPresent);
        await NotifyAsync(server);
        states.Add(camera.IsPresent);
        await NotifyAsync(server, TestOnvifServer.CreateNotification(topic, name, end));
        states.Add(camera.IsPresent);

        // Assert
        Assert.Equal([null, false, true, true, false], states);
        Assert.Null(camera.MotionStatusMessage);
        Assert.Equal((ServiceStatus.Running, null), (camera.Status, camera.StatusMessage));
        Assert.Empty(_logger.Entries);
    }

    [Fact]
    public async Task WhenMotionIsRead_ThenTheRequestsAreTheOnesOfTheStandard()
    {
        // Arrange
        await using var server = new TestOnvifServer();
        var camera = await StartAsync(server);

        // Act
        await NotifyAsync(server);
        await NotifyAsync(server);
        _timeProvider.Advance(TimeSpan.FromSeconds(29));
        server.Notify();
        await WaitForRequestsAsync(server, Pull, 4);
        await camera.StopAsync(CancellationToken.None);
        await WaitForRequestsAsync(server, "Unsubscribe", 1);

        // Assert
        const string events = "http://www.onvif.org/ver10/events/wsdl";
        const string notifications = "http://docs.oasis-open.org/wsn/b-2";
        const string manager = "http://docs.oasis-open.org/wsn/bw-2/SubscriptionManager";
        var requests = GetRequests(server);
        Assert.Equal([Subscribe, Pull, Pull, Pull, "Renew", Pull, "Unsubscribe"], requests.Select(request => request.Action));
        AssertRequest(requests[0], $"""<{Subscribe} xmlns="{events}"><InitialTerminationTime>PT60S</InitialTerminationTime></{Subscribe}>""", $"{events}/EventPortType/{Subscribe}Request", $"http://127.0.0.1:{server.Port}/onvif/event_service");
        AssertSubscriptionRequest(requests[1], $"""<{Pull} xmlns="{events}"><Timeout>PT1S</Timeout><MessageLimit>20</MessageLimit></{Pull}>""", $"{events}/PullPointSubscription/{Pull}Request");
        AssertSubscriptionRequest(requests[2], $"""<{Pull} xmlns="{events}"><Timeout>PT30S</Timeout><MessageLimit>20</MessageLimit></{Pull}>""", $"{events}/PullPointSubscription/{Pull}Request");
        AssertSubscriptionRequest(requests[4], $"""<Renew xmlns="{notifications}"><TerminationTime>PT60S</TerminationTime></Renew>""", $"{manager}/RenewRequest");
        AssertSubscriptionRequest(requests[6], $"""<Unsubscribe xmlns="{notifications}"/>""", $"{manager}/UnsubscribeRequest");

        void AssertSubscriptionRequest(TestOnvifServer.Request request, string body, string action) =>
            AssertRequest(request, body, action, $"http://127.0.0.1:{server.SubscriptionPort}/event-1?id=1");
    }

    [Fact]
    public async Task WhenTheSubscriptionIsNamedByAReferenceParameter_ThenItIsSentBackWithEveryRequestToIt()
    {
        // Arrange
        await using var server = new TestOnvifServer { SubscriptionId = "subscription7" };
        var camera = await StartAsync(server);
        await NotifyAsync(server, CreateMotion("true"));

        // Act
        _timeProvider.Advance(TimeSpan.FromSeconds(29));
        server.Notify();
        await WaitForRequestsAsync(server, Pull, 3);
        await camera.StopAsync(CancellationToken.None);
        await WaitForRequestsAsync(server, "Unsubscribe", 1);

        // Assert
        var requests = GetRequests(server);
        Assert.Equal([Subscribe, Pull, Pull, "Renew", Pull, "Unsubscribe"], requests.Select(request => request.Action));
        Assert.Empty(_logger.Entries);
        Assert.Equal(["Action", "To"], GetHeaderNames(requests[0]));
        Assert.All(requests.Skip(1), request =>
        {
            Assert.Equal(["Action", "To", "SubscriptionId"], GetHeaderNames(request));
            Assert.Contains(">subscription7</", request.Text, StringComparison.Ordinal);
            Assert.Contains("IsReferenceParameter=\"true\"", request.Text, StringComparison.Ordinal);
        });

        static IEnumerable<string> GetHeaderNames(TestOnvifServer.Request request) =>
            XDocument.Parse(request.Text).Root!.Elements().First().Elements().Select(element => element.Name.LocalName);
    }

    [Fact]
    public async Task WhenSeveralRulesReportMotion_ThenItIsPresentUntilAllHaveEnded()
    {
        // Arrange
        await using var server = new TestOnvifServer();
        var camera = await StartAsync(server);
        await NotifyAsync(server, CreateMotion("true", "rule1"), CreateMotion("true", "rule2"), TestOnvifServer.CreateNotification(MotionAlarm, "State", "true"));

        // Act & Assert
        await NotifyAsync(server, CreateMotion("false", "rule1"));
        Assert.True(camera.IsPresent);
        await NotifyAsync(server, TestOnvifServer.CreateNotification(MotionAlarm, "State", "false"));
        Assert.True(camera.IsPresent);
        await NotifyAsync(server, CreateMotion("false", "rule2"));
        Assert.False(camera.IsPresent);
    }

    [Theory]
    [InlineData("IsMotion")]
    [InlineData(null)] // A message without data
    public async Task WhenARuleIsDeletedDuringMotion_ThenItsMotionEnds(string? name)
    {
        // Arrange
        await using var server = new TestOnvifServer();
        var camera = await StartAsync(server);
        await NotifyAsync(server, CreateMotion("true"));

        // Act
        await NotifyAsync(server, TestOnvifServer.CreateNotification(CellMotion, name, "true", operation: "Deleted"));

        // Assert
        Assert.False(camera.IsPresent);
    }

    [Fact]
    public async Task WhenMoreRulesReportMotionThanAreRemembered_ThenTheOthersAreIgnored()
    {
        // Arrange
        await using var server = new TestOnvifServer();
        var camera = await StartAsync(server);
        var rules = Enumerable.Range(1, 65).Select(index => $"rule{index}").ToArray();
        await NotifyAsync(server, [.. rules.Select(rule => CreateMotion("true", rule))]);
        await NotifyAsync(server, [.. rules.Take(63).Select(rule => CreateMotion("false", rule))]);
        Assert.True(camera.IsPresent);

        // Act
        await NotifyAsync(server, CreateMotion("false", "rule64"));

        // Assert
        Assert.False(camera.IsPresent);
    }

    [Theory]
    [InlineData(900, true)]
    [InlineData(1024, false)]
    public async Task WhenTheNameOfARuleIsTooLong_ThenItsMotionIsIgnored(int length, bool isPresent)
    {
        // Arrange
        await using var server = new TestOnvifServer();
        var camera = await StartAsync(server);

        // Act
        await NotifyAsync(server, CreateMotion("true", new string('r', length)));

        // Assert
        Assert.Equal(isPresent, camera.IsPresent);
    }

    [Theory]
    [InlineData("tns1:RuleEngine/PeopleDetector/People", "IsPeople", "true")]
    [InlineData("tns1:RuleEngine/TamperDetector/Tamper", "IsTamper", "true")]
    [InlineData("tns1:RuleEngine/PeopleDetector/Motion", "IsMotion", "true")]
    [InlineData("tns1:RuleEngine/CellMotionDetector/Motion/More", "IsMotion", "true")]
    [InlineData(CellMotion, "State", "true")]
    [InlineData(MotionAlarm, "IsMotion", "true")]
    [InlineData(CellMotion, "IsMotion", "maybe")]
    [InlineData("", "IsMotion", "true")]
    public async Task WhenSomethingElseIsReported_ThenItIsIgnored(string topic, string name, string value)
    {
        // Arrange
        await using var server = new TestOnvifServer();
        var camera = await StartAsync(server);

        // Act
        await NotifyAsync(server, TestOnvifServer.CreateNotification(topic, name, value), "<NotificationMessage/>", "<Other/>");

        // Assert
        Assert.False(camera.IsPresent);
        Assert.Null(camera.MotionStatusMessage);
    }

    [Fact]
    public async Task WhenTheCameraAnswersAtOnce_ThenItIsAskedOnceASecond()
    {
        // Arrange
        await using var server = new TestOnvifServer();
        await StartAsync(server);

        // Act & Assert: an answer with motion is no reason to ask faster either.
        for (var count = 1; count <= 3; count++)
        {
            server.Notify(CreateMotion("true"));
            await WaitForDelaysAsync(OneSecond, count);
            _timeProvider.Advance(TimeSpan.FromMilliseconds(999));
            Assert.Equal(count, CountRequests(server, Pull));
            _timeProvider.Advance(TimeSpan.FromMilliseconds(1));
            await WaitForRequestsAsync(server, Pull, count + 1);
        }
    }

    [Theory]
    [InlineData(39.9, true)]
    [InlineData(40, false)]
    public async Task WhenTheCameraHoldsTheRequest_ThenItHas10SecondsMoreThanItWaitsForMotion(double seconds, bool isInTime)
    {
        // Arrange
        await using var server = new TestOnvifServer();
        var camera = await StartAsync(server);
        await NotifyAsync(server);

        // Act
        _timeProvider.Advance(TimeSpan.FromSeconds(seconds));
        server.Notify(CreateMotion("true"));

        // Assert
        (bool?, string?) expected = isInTime ? (true, null) : (null, GetMessage(server, "did not answer."));
        await AsyncTestHelpers.WaitUntilAsync(() => (camera.IsPresent, camera.MotionStatusMessage) == expected);
    }

    [Theory]
    [InlineData("stop")]
    [InlineData("turnOff")]
    [InlineData("removeAddress")]
    public async Task WhenMotionIsNotReadAnymore_ThenTheRunningRequestEndsAndTheCameraIsUnsubscribed(string action)
    {
        // Arrange
        await using var server = new TestOnvifServer();
        var camera = await StartAsync(server);
        await NotifyAsync(server, CreateMotion("true"));

        // Act
        if (action == "stop")
        {
            await camera.StopAsync(CancellationToken.None);
        }
        else
        {
            camera.DetectMotion = action != "turnOff";
            camera.StreamUrl = action == "removeAddress" ? null : camera.StreamUrl;
            await camera.ApplyConfigurationAsync(CancellationToken.None);
        }

        // Assert
        Assert.Null(camera.IsPresent);
        await WaitForRequestsAsync(server, "Unsubscribe", 1); // Sent only after the running request has ended
        Assert.Equal([Subscribe, Pull, Pull, "Unsubscribe"], GetRequests(server).Select(request => request.Action));
        Assert.Null(camera.IsPresent);
        Assert.Null(camera.MotionStatusMessage);
        Assert.Empty(_logger.Entries);
    }

    [Fact]
    public async Task WhenConfigurationIsApplied_ThenMotionIsReadWithTheNewOne()
    {
        // Arrange
        await using var server = new TestOnvifServer();
        await using var newServer = new TestOnvifServer();
        var camera = await StartAsync(server);
        await NotifyAsync(server, CreateMotion("true"));

        // Act
        camera.OnvifPort = newServer.Port;
        await camera.ApplyConfigurationAsync(CancellationToken.None);

        // Assert
        Assert.Null(camera.IsPresent);
        await WaitForRequestsAsync(server, "Unsubscribe", 1);
        await WaitForRequestsAsync(newServer, Pull, 1);
        await NotifyAsync(newServer, CreateMotion("true"));
        Assert.True(camera.IsPresent);
    }

    [Fact]
    public async Task WhenCameraIsRemoved_ThenTheRunningRequestEndsAndTheCameraIsUnsubscribed()
    {
        // Arrange
        await using var server = new TestOnvifServer();
        var services = new ServiceCollection().AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry().WithHostedServices(services);
        await using var provider = services.BuildServiceProvider();
        var handler = provider.GetRequiredService<IHostedService>();
        await handler.StartAsync(CancellationToken.None);
        var camera = CreateCamera(server);
        var home = new TestHome(context) { Camera = camera };
        await WaitForRequestsAsync(server, Pull, 1);

        // Act
        home.Camera = null;

        // Assert
        await WaitForRequestsAsync(server, "Unsubscribe", 1);
        await AsyncTestHelpers.WaitUntilAsync(() => camera.Status == ServiceStatus.Stopped);
        Assert.Null(camera.IsPresent);
        await handler.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task WhenTheEndOfTheSubscriptionIsNotAnswered_ThenStoppingDoesNotWaitAndItHas3Seconds()
    {
        // Arrange
        await using var server = new TestOnvifServer { Ignores = "Unsubscribe" };
        var camera = await StartAsync(server);

        // Act
        var stopping = camera.StopAsync(CancellationToken.None);

        // Assert
        Assert.True(stopping.IsCompletedSuccessfully);
        await WaitForRequestsAsync(server, "Unsubscribe", 1);
        await _timeProvider.WaitForTimerAsync(TimeSpan.FromSeconds(3));
    }

    [Fact]
    public async Task WhenTheCameraIsLostDuringMotion_ThenNothingIsKnownUntilItAnswersAgain()
    {
        // Arrange
        var fails = false;
        await using var server = new TestOnvifServer { AnswerInstead = action => fails && action == Pull ? TestOnvifServer.CreateFault("Busy") : null };
        var camera = CreateCamera(server);
        var states = new ConcurrentQueue<bool?>();
        camera.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(RtspCamera.IsPresent) && camera.IsPresent != states.LastOrDefault())
            {
                states.Enqueue(camera.IsPresent);
            }
        };
        await camera.StartAsync(CancellationToken.None);
        await WaitForRequestsAsync(server, Pull, 1);
        await NotifyAsync(server);
        fails = true;
        server.Notify(CreateMotion("true"));
        await WaitForDelaysAsync(OneSecond, 2);

        // Act
        _timeProvider.Advance(OneSecond);
        await AsyncTestHelpers.WaitUntilAsync(() => camera.MotionStatusMessage is not null);

        // Assert
        Assert.Null(camera.IsPresent);
        Assert.Equal(GetMessage(server, "answered with error 400."), camera.MotionStatusMessage);
        Assert.Equal((ServiceStatus.Running, null), (camera.Status, camera.StatusMessage));

        // Act
        fails = false;
        await WaitForDelaysAsync(OneSecond, 3); // The time until it is tried again
        _timeProvider.Advance(OneSecond);
        await WaitForRequestsAsync(server, Subscribe, 2);
        await WaitForRequestsAsync(server, Pull, 4);
        await NotifyAsync(server);

        // Assert
        Assert.Equal([false, true, null, false], states);
        Assert.Null(camera.MotionStatusMessage);
        Assert.Equal([GetMessage(server, "answered with error 400.")], _logger.Warnings);
    }

    [Fact]
    public async Task WhenTheCameraFailsAgain_ThenItIsAskedLessOftenUntilASubscriptionLastsAndLoggedOnceUntilOneIsRenewed()
    {
        // Arrange
        var fails = Pull;
        await using var server = new TestOnvifServer { AnswerInstead = action => action == fails ? TestOnvifServer.CreateFault("Busy") : null };
        var camera = CreateCamera(server);

        // Act
        await camera.StartAsync(CancellationToken.None);

        // Assert
        await FailAsync(1, 2, 4, 8, 15);

        // Act: a subscription that fails before it is due to be renewed
        fails = null;
        _timeProvider.Advance(TimeSpan.FromSeconds(15));
        await WaitForRequestsAsync(server, Pull, 6);
        server.Notify();
        await WaitForDelaysAsync(OneSecond, 2);
        fails = Pull;
        _timeProvider.Advance(OneSecond);

        // Assert
        await WaitForDelaysAsync(TimeSpan.FromSeconds(15), 2);

        // Act: one that the camera does not renew
        fails = "Renew";
        _timeProvider.Advance(TimeSpan.FromSeconds(15));
        await WaitForRequestsAsync(server, Pull, 8);
        _timeProvider.Advance(TimeSpan.FromSeconds(10));
        server.Notify();
        await WaitForRequestsAsync(server, Pull, 9);
        _timeProvider.Advance(TimeSpan.FromSeconds(30));
        server.Notify();

        // Assert
        await WaitForDelaysAsync(OneSecond, 3);
        Assert.Single(_logger.Warnings);

        // Act: one that is renewed
        fails = null;
        _timeProvider.Advance(OneSecond);
        await WaitForRequestsAsync(server, Pull, 10);
        _timeProvider.Advance(TimeSpan.FromSeconds(10));
        server.Notify();
        await WaitForRequestsAsync(server, Pull, 11);
        fails = Pull;
        _timeProvider.Advance(TimeSpan.FromSeconds(30));
        server.Notify();

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => _logger.Warnings.Count() == 2);
        Assert.Equal(2, CountRequests(server, "Renew"));
        await WaitForDelaysAsync(OneSecond, 4);

        async Task FailAsync(params int[] delays)
        {
            foreach (var delay in delays)
            {
                await WaitForDelaysAsync(TimeSpan.FromSeconds(delay), 1);
                if (delay != delays[^1])
                {
                    _timeProvider.Advance(TimeSpan.FromSeconds(delay));
                }
            }
        }
    }

    [Theory]
    [InlineData("GetCapabilities")]
    [InlineData(Pull)]
    [InlineData("Unsubscribe")]
    public async Task WhenTheLoginIsRefused_ThenItIsNotTriedAgainForAMinute(string refused)
    {
        // Arrange
        var answers = new Dictionary<string, TestOnvifServer.Answer>
        {
            [Pull] = TestOnvifServer.CreateFault("Busy"),
            [refused] = TestOnvifServer.CreateFault("NotAuthorized")
        };
        await using var server = new TestOnvifServer { AnswerInstead = answers.GetValueOrDefault };
        var camera = CreateCamera(server);

        // Act
        await camera.StartAsync(CancellationToken.None);
        await WaitForDelaysAsync(TimeSpan.FromMinutes(1), 1);

        // Assert
        Assert.Equal(GetMessage(server, refused == "Unsubscribe" ? "answered with error 400." : "refused the login."), camera.MotionStatusMessage);
        Assert.Equal(refused == "GetCapabilities" ? null : refused, GetRequests(server).LastOrDefault()?.Action);
        Assert.Null(camera.IsPresent);
        await WaitForRequestsAsync(server, "GetCapabilities", 2); // The other one is for the position
        Assert.Equal(2, CountRequests(server, "GetCapabilities"));

        // Act
        _timeProvider.Advance(TimeSpan.FromMinutes(1));

        // Assert
        await WaitForRequestsAsync(server, "GetCapabilities", 3);
    }

    [Fact]
    public async Task WhenThePasswordIsWrong_ThenNeitherStateNorLogContainsTheLogin()
    {
        // Arrange
        await using var server = new TestOnvifServer { Username = "viewer", Password = "correct-horse-battery" };
        var camera = CreateCamera(server);
        camera.Username = "viewer";
        camera.Password = "wrong-password";

        // Act
        await camera.StartAsync(CancellationToken.None);
        await WaitForDelaysAsync(TimeSpan.FromMinutes(1), 1);
        await AsyncTestHelpers.WaitUntilAsync(() => _logger.Entries.Count == 2); // The other one is about the position

        // Assert
        Assert.Equal(2, CountRequests(server, "GetCapabilities"));
        Assert.Empty(GetRequests(server));
        Assert.Equal(GetMessage(server, "refused the login."), camera.MotionStatusMessage);
        var logged = string.Join(' ', _logger.Entries.Select(entry => $"{entry.Message} {entry.Exception}"));
        Assert.All(["viewer", "wrong-password", "stream1"], secret => Assert.DoesNotContain(secret, logged, StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenOnlyTheSubscriptionNeedsTheLogin_ThenAWrongPasswordIsSentOnceAMinute()
    {
        // Arrange
        await using var server = new TestOnvifServer { Username = "viewer", Password = "correct-horse-battery", HasOpenCapabilities = true };
        var camera = CreateCamera(server);
        camera.Username = "viewer";
        camera.Password = "wrong-password";

        // Act
        await camera.StartAsync(CancellationToken.None);
        for (var minute = 1; minute <= 3; minute++)
        {
            await WaitForDelaysAsync(TimeSpan.FromMinutes(1), minute);

            // Assert
            Assert.Equal(minute, CountRequests(server, Subscribe));
            Assert.Equal(GetMessage(server, "refused the login."), camera.MotionStatusMessage);

            // Act: the clock of the camera goes on as well, because a changed one is a reason to try again.
            server.ClockOffset += TimeSpan.FromMinutes(1);
            _timeProvider.Advance(TimeSpan.FromMinutes(1));
        }
    }

    [Fact]
    public async Task WhenTheCameraNeedsALogin_ThenEveryRequestHasIt()
    {
        // Arrange
        await using var server = new TestOnvifServer { Username = "viewer", Password = "correct-horse-battery" };
        var camera = CreateCamera(server);
        camera.Username = server.Username;
        camera.Password = server.Password;
        await camera.StartAsync(CancellationToken.None);
        await WaitForRequestsAsync(server, Pull, 1);

        // Act
        await NotifyAsync(server, CreateMotion("true"));
        await camera.StopAsync(CancellationToken.None);
        await WaitForRequestsAsync(server, "Unsubscribe", 1);

        // Assert
        Assert.Equal(
            [Subscribe, Pull, Pull, "Unsubscribe"],
            GetRequests(server).Select(request => request.Action));
        Assert.All(server.ReceivedRequests, request => Assert.DoesNotContain(server.Password, request.Text, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("", null, "offers no events over ONVIF, so it cannot report motion.")]
    [InlineData("ftp://127.0.0.1/onvif/event_service", null, "sent an address that cannot be used.")]
    [InlineData(null, "", "sent an address that cannot be used.")]
    [InlineData(null, "https://127.0.0.1/event-1", "sent an address that cannot be used.")]
    public async Task WhenTheCameraNamesNoUsableAddress_ThenTheMessageSaysSo(string? eventsAddress, string? subscriptionAddress, string problem)
    {
        // Arrange
        await using var server = new TestOnvifServer { EventsAddress = eventsAddress, SubscriptionAddress = subscriptionAddress };
        var camera = CreateCamera(server);

        // Act
        await camera.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => camera.MotionStatusMessage is not null);

        // Assert
        Assert.Equal(GetMessage(server, problem), camera.MotionStatusMessage);
        Assert.DoesNotContain(server.ReceivedRequests, request => request.Action == Pull);
    }

    [Fact]
    public async Task WhenAReferenceParameterIsSlowToWrite_ThenItIsRefusedAndNotSentBack()
    {
        // Arrange
        // To write each of the many attributes, every prefix of the outer element is compared with those of the inner one, until
        // the one is found that is not declared again. Small enough to take only seconds for each request without the limit.
        var parameter =
            $"<a:Outer xmlns:a=\"urn:brand\" xmlns:q=\"urn:first\" {Declare("urn:first")}><a:Inner {Declare("urn:second")}>" +
            $"{string.Concat(Enumerable.Repeat("<x q:y=\"\"/>", 3000))}</a:Inner></a:Outer>";
        await using var server = new TestOnvifServer { ReferenceParameters = parameter };
        var camera = CreateCamera(server);

        // Act
        await camera.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => camera.MotionStatusMessage is not null, TestTimeouts.Default);

        // Assert
        Assert.Equal(GetMessage(server, "sent data that cannot be read."), camera.MotionStatusMessage);
        Assert.DoesNotContain(server.ReceivedRequests, request => request.Action == Pull);

        string Declare(string name) => string.Join(' ', Enumerable.Range(0, 1000).Select(index => $"xmlns:p{index}=\"{name}\""));
    }

    [Fact]
    public async Task WhenDetectMotionIsOff_ThenTheCameraIsNotAsked()
    {
        // Arrange
        await using var server = new TestOnvifServer { Profiles = [Profile] };
        var camera = CreateCamera(server);
        camera.DetectMotion = new RtspCamera(_logger).DetectMotion;

        // Act
        await camera.StartAsync(CancellationToken.None);
        await camera.ApplyConfigurationAsync(CancellationToken.None);
        await MoveAsync(camera);

        // Assert
        Assert.False(camera.DetectMotion);
        Assert.Null(camera.IsPresent);
        Assert.Null(camera.MotionStatusMessage);
        Assert.Equal(["ContinuousMove"], GetRequests(server).Select(request => request.Action));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(65536)]
    public async Task WhenOnvifPortIsMissingOrInvalid_ThenTheMessageSaysSo(int? port)
    {
        // Arrange
        await using var server = new TestOnvifServer();
        var camera = CreateCamera(server);
        camera.OnvifPort = port;

        // Act
        await camera.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => camera.MotionStatusMessage is not null);

        // Assert
        Assert.Equal("The camera has no valid ONVIF port.", camera.MotionStatusMessage);
        Assert.Null(camera.IsPresent);
        Assert.Empty(server.ReceivedRequests);
        Assert.Equal(0, _timeProvider.TimerCount);
    }

    [Fact]
    public async Task WhenTheCameraIsAskedForMotion_ThenItCanBeMovedInTheMeantime()
    {
        // Arrange
        await using var server = new TestOnvifServer { Profiles = [Profile] };
        var camera = await StartAsync(server);

        // Act
        await MoveAsync(camera);

        // Assert
        Assert.Equal("ContinuousMove", server.ReceivedRequests[^1].Action);
        await NotifyAsync(server, CreateMotion("true"));
        Assert.True(camera.IsPresent);
    }

    [Fact]
    public async Task WhenAListenerOfTheStateThrows_ThenReadingGoesOn()
    {
        // Arrange
        await using var server = new TestOnvifServer();
        var camera = await StartAsync(server);
        camera.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(RtspCamera.IsPresent) && camera.IsPresent == true)
            {
                throw new InvalidOperationException("Broken listener");
            }
        };

        // Act
        await NotifyAsync(server, CreateMotion("true"));
        await NotifyAsync(server, CreateMotion("false"));

        // Assert
        Assert.False(camera.IsPresent);
        Assert.Equal(1, CountRequests(server, Subscribe));
        Assert.Equal("The state of the camera could not be updated.", Assert.Single(_logger.Entries).Message);
    }

    [Fact]
    public async Task WhenCameraIsStartedInsideATransaction_ThenMotionIsNotPartOfIt()
    {
        // Arrange
        await using var server = new TestOnvifServer();
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry().WithTransactions();
        var camera = CreateCamera(server);
        _ = new TestHome(context) { Camera = camera };

        // Act
        using (await context.BeginTransactionAsync(TransactionFailureHandling.BestEffort))
        {
            await camera.StartAsync(CancellationToken.None);
            await WaitForRequestsAsync(server, Pull, 1);
            await NotifyAsync(server, CreateMotion("true"));
        }

        // Assert
        Assert.True(camera.IsPresent);
    }

    private static string CreateMotion(string value, string rule = "rule1") => TestOnvifServer.CreateNotification(CellMotion, "IsMotion", value, rule);

    private RtspCamera CreateCamera(TestOnvifServer server) => new(_logger)
    {
        StreamUrl = "rtsp://127.0.0.1:554/stream1",
        OnvifPort = server.Port,
        DetectMotion = true,
        TimeProvider = _timeProvider
    };

    /// <summary>Returns a camera whose first request for notifications waits.</summary>
    private async Task<RtspCamera> StartAsync(TestOnvifServer server)
    {
        var camera = CreateCamera(server);
        await camera.StartAsync(CancellationToken.None);
        await WaitForRequestsAsync(server, Pull, 1);
        return camera;
    }

    /// <summary>Answers the request for notifications that waits, and returns when they are handled and the next request waits.</summary>
    private async Task NotifyAsync(TestOnvifServer server, params string[] notifications)
    {
        var requestCount = CountRequests(server, Pull);
        var delayCount = CountDelays(OneSecond);
        server.Notify(notifications);
        await WaitForDelaysAsync(OneSecond, delayCount + 1);
        _timeProvider.Advance(OneSecond);
        await WaitForRequestsAsync(server, Pull, requestCount + 1);
    }

    private static Task MoveAsync(ICameraMovementController camera) =>
        camera.MoveAsync(1, 0, 0, CancellationToken.None).WaitAsync(TestTimeouts.Default);

    private int CountDelays(TimeSpan delay) => _timeProvider.DueTimes.Count(dueTime => dueTime == delay);

    private Task WaitForDelaysAsync(TimeSpan delay, int count) => AsyncTestHelpers.WaitUntilAsync(
        () => CountDelays(delay) >= count, () => $"{count} delays of {delay} in {string.Join(", ", _timeProvider.DueTimes)}");

    /// <summary>All requests but the ones that start the reading of motion and of the position in any order, and the position.</summary>
    private static TestOnvifServer.Request[] GetRequests(TestOnvifServer server) =>
        [.. server.ReceivedRequests.Where(request => request.Action is not ("GetSystemDateAndTime" or "GetCapabilities" or "GetProfiles" or "GetStatus"))];

    private static int CountRequests(TestOnvifServer server, string action) => server.ReceivedRequests.Count(request => request.Action == action);

    private static Task WaitForRequestsAsync(TestOnvifServer server, string action, int count) => AsyncTestHelpers.WaitUntilAsync(
        () => CountRequests(server, action) >= count,
        () => $"{count} of {action} in {string.Join(", ", server.ReceivedRequests.Select(request => request.Action))}");

    [AssertionMethod]
    private static void AssertRequest(TestOnvifServer.Request request, string body, string action, string address)
    {
        XNamespace envelope = "http://www.w3.org/2003/05/soap-envelope";
        XNamespace addressing = "http://www.w3.org/2005/08/addressing";
        var message = XDocument.Parse(request.Text).Root!;
        Assert.Equal(XElement.Parse(body).ToString(), message.Element(envelope + "Body")!.Elements().Single().ToString());
        Assert.Equal(action, message.Element(envelope + "Header")!.Element(addressing + "Action")!.Value);
        Assert.Equal(address, message.Element(envelope + "Header")!.Element(addressing + "To")!.Value);
        Assert.Equal($"application/soap+xml; charset=utf-8; action=\"{action}\"", request.ContentType);
        Assert.Equal(new Uri(address).AbsolutePath, request.Path);
    }

    private static string GetMessage(TestOnvifServer server, string problem) => $"The camera at 127.0.0.1:{server.Port} {problem}";
}
