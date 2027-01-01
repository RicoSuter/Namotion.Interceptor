using System.Net;
using System.Net.Sockets;
using System.Text;
using HomeBlaze.Cameras.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Namotion.Devices.RtspCameras.Onvif;
using Namotion.Devices.RtspCameras.Tests.Testing;
using Namotion.Interceptor.Testing;

namespace Namotion.Devices.RtspCameras.Tests.Onvif;

public class OnvifClientTests
{
    private const string Username = "viewer";
    private const string Password = "correct-horse-battery";
    private const string SecretPath = "/secret-path";
    private const string Unreadable = "sent data that cannot be read.";

    private static readonly TestOnvifServer.Profile[] Profiles =
    [
        new("main", "H264", 2560, 1440, $"rtsp://{TestOnvifServer.AnnouncedHost}:8554{SecretPath}?channel=1&subtype=0", Movement: new() { CanPan = true, CanTilt = true }),
        new("minor", "H264", 640, 360, $"rtsp://{TestOnvifServer.AnnouncedHost}/stream2", VideoSource: "source2"),
        new("other", "H265", 3840, 2160, $"rtsp://{TestOnvifServer.AnnouncedHost}/stream3"),
        new("empty", null, 0, 0, "")
    ];

    [Fact]
    public async Task WhenProfilesAreRead_ThenTheirValuesAndAddressesOnTheChosenHostAreReturned()
    {
        // Arrange
        await using var server = CreateServer();

        // Act
        var profiles = await ReadAsync(server);

        // Assert
        Assert.Equal(
            [
                new OnvifMediaProfile("main", new Uri($"rtsp://127.0.0.1:8554{SecretPath}?channel=1&subtype=0"), 2560, 1440, "H264", new CameraMovementCapabilities { CanPan = true, CanTilt = true }, "source1", CanPanAndTiltToPosition: true),
                new OnvifMediaProfile("minor", new Uri("rtsp://127.0.0.1/stream2"), 640, 360, "H264", null, "source2"),
                new OnvifMediaProfile("other", null, 3840, 2160, "H265", null, "source1"),
                new OnvifMediaProfile("empty", null, 0, 0, null, null, "source1")
            ],
            profiles);
        Assert.Equal(
            ["GetSystemDateAndTime", "GetCapabilities", "GetProfiles", "GetStreamUri", "GetStreamUri"],
            server.ReceivedRequests.Select(request => request.Action));
    }

    [Fact]
    public async Task WhenProfilesAreRead_ThenThePasswordIsNeverSentAndTheTimeIsAskedWithoutTheLogin()
    {
        // Arrange
        await using var server = CreateServer();

        // Act
        await ReadAsync(server);

        // Assert
        Assert.All(server.ReceivedRequests, request => Assert.DoesNotContain(Password, request.Text, StringComparison.Ordinal));
        Assert.DoesNotContain(Username, server.ReceivedRequests[0].Text, StringComparison.Ordinal);
        Assert.Equal(
            "application/soap+xml; charset=utf-8; action=\"http://www.onvif.org/ver10/media/wsdl/GetProfiles\"",
            server.ReceivedRequests[2].ContentType);
    }

    [Fact]
    public async Task WhenCameraNeedsNoLogin_ThenNoneIsSent()
    {
        // Arrange
        await using var server = new TestOnvifServer { Profiles = Profiles };

        // Act
        var profiles = await ReadAsync(server);

        // Assert
        Assert.Equal(4, profiles.Length);
        Assert.All(server.ReceivedRequests, request => Assert.DoesNotContain("Security", request.Text, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    [InlineData(-24 * 365 * 50)]
    public async Task WhenTheClockOfTheCameraIsWrong_ThenTheLoginStillWorks(int hours)
    {
        // Arrange
        await using var server = new TestOnvifServer { Username = Username, Password = Password, Profiles = Profiles, ClockOffset = TimeSpan.FromHours(hours) };

        // Act
        var profiles = await ReadAsync(server);

        // Assert
        Assert.Equal(4, profiles.Length);
    }

    [Theory]
    [InlineData("<GetSystemDateAndTimeResponse/>")]
    [InlineData("<GetSystemDateAndTimeResponse><UTCDateTime><Time><Hour>23</Hour><Minute>59</Minute><Second>59</Second></Time><Date><Year>9999</Year><Month>12</Month><Day>31</Day></Date></UTCDateTime></GetSystemDateAndTimeResponse>")]
    [InlineData("<GetSystemDateAndTimeResponse><UTCDateTime><Time><Hour>25</Hour><Minute>0</Minute><Second>0</Second></Time><Date><Year>2026</Year><Month>13</Month><Day>1</Day></Date></UTCDateTime></GetSystemDateAndTimeResponse>")]
    [InlineData("<GetSystemDateAndTimeResponse><UTCDateTime><Time><Hour>23</Hour><Minute>59</Minute><Second>59</Second></Time><Date><Year>99999</Year><Month>12</Month><Day>31</Day></Date></UTCDateTime></GetSystemDateAndTimeResponse>")]
    public async Task WhenTheCameraNamesNoUsableTime_ThenTheOwnTimeIsUsed(string answer)
    {
        // Arrange
        await using var server = CreateServer(action => action == "GetSystemDateAndTime" ? TestOnvifServer.CreateAnswer(answer) : null);

        // Act
        var profiles = await ReadAsync(server);

        // Assert
        Assert.Equal(4, profiles.Length);
    }

    [Theory]
    [InlineData("Unauthorized")]
    [InlineData("LoginFault")]
    [InlineData("OtherFault")]
    [InlineData("Text")]
    [InlineData("Large")]
    public async Task WhenTheCameraRefusesToTellItsTime_ThenTheOwnTimeIsUsed(string answer)
    {
        // Arrange
        var instead = answer switch
        {
            "Unauthorized" => new TestOnvifServer.Answer(HttpStatusCode.Unauthorized, []),
            "LoginFault" => TestOnvifServer.CreateFault("NotAuthorized"),
            "OtherFault" => TestOnvifServer.CreateFault("ActionNotSupported", HttpStatusCode.InternalServerError),
            "Text" => new TestOnvifServer.Answer(HttpStatusCode.OK, "text"u8.ToArray()),
            _ => TestOnvifServer.CreateAnswer(new string(' ', 256 * 1024))
        };
        await using var server = CreateServer(action => action == "GetSystemDateAndTime" ? instead : null);

        // Act
        var profiles = await ReadAsync(server);

        // Assert
        Assert.Equal(4, profiles.Length);
    }

    [Theory]
    [InlineData(Username, "wrong-password")]
    [InlineData("somebody", Password)]
    [InlineData(null, null)]
    public async Task WhenTheLoginIsWrong_ThenTheMessageSaysSo(string? username, string? password)
    {
        // Arrange
        await using var server = CreateServer();

        // Act
        var failure = await GetFailureAsync(server, username, password);

        // Assert
        Assert.Equal(GetMessage(server, "refused the login."), failure.Message);
    }

    [Fact]
    public async Task WhenTheLoginIsWrongAndTheCapabilitiesNeedNone_ThenItIsTriedOnce()
    {
        // Arrange
        await using var server = new TestOnvifServer { Username = Username, Password = Password, Profiles = Profiles, HasOpenCapabilities = true };

        // Act
        var failure = await GetFailureAsync(server, Username, "wrong-password");

        // Assert
        Assert.Equal(GetMessage(server, "refused the login."), failure.Message);
        Assert.Single(server.ReceivedRequests, request => request.Action == "GetProfiles");
    }

    public static TheoryData<string, string> UnusableAnswers() => new()
    {
        { "Unauthorized", "refused the login." },
        { "FaultWithSuccess", "refused the login." },
        { "OldFault", "refused the login." },
        { "SpacedFault", "refused the login." },
        { "DeepFault", "answered with error 400." },
        { "OtherFault", "answered with error 400." },
        { "OtherFaultWithSuccess", Unreadable },
        { "NotFound", "answered with error 404." },
        { "Redirect", "answered with error 302." },
        { "Large", Unreadable },
        { "Dtd", Unreadable },
        { "ExternalDtd", Unreadable },
        { "Deep", Unreadable },
        { "Text", Unreadable },
        { "Empty", Unreadable },
        { "OtherAnswer", Unreadable }
    };

    [Theory]
    [MemberData(nameof(UnusableAnswers))]
    public async Task WhenAnAnswerCannotBeUsed_ThenTheMessageSaysWhyWithoutTheLogin(string answer, string problem)
    {
        // Arrange
        await using var other = new TestOnvifServer();
        var instead = answer switch
        {
            "Unauthorized" => new TestOnvifServer.Answer(HttpStatusCode.Unauthorized, []),
            "FaultWithSuccess" => TestOnvifServer.CreateFault("NotAuthorized", HttpStatusCode.OK),
            "OldFault" => TestOnvifServer.CreateAnswer("<e:Fault><faultcode>ter:NotAuthorized</faultcode></e:Fault>", HttpStatusCode.InternalServerError),
            "SpacedFault" => TestOnvifServer.CreateAnswer("<e:Fault><e:Value>\n ter:NotAuthorized\n </e:Value></e:Fault>", HttpStatusCode.BadRequest),
            "DeepFault" => TestOnvifServer.CreateAnswer($"<e:Fault><e:Value>{Nest("ter:NotAuthorized")}</e:Value></e:Fault>", HttpStatusCode.BadRequest),
            "OtherFault" => TestOnvifServer.CreateFault(Username),
            "OtherFaultWithSuccess" => TestOnvifServer.CreateFault("ActionNotSupported", HttpStatusCode.OK),
            "NotFound" => new TestOnvifServer.Answer(HttpStatusCode.NotFound, "<html><br></html>"u8.ToArray()),
            "Redirect" => new TestOnvifServer.Answer(HttpStatusCode.Redirect, [], other.DeviceAddress.AbsoluteUri),
            "Large" => TestOnvifServer.CreateAnswer("<GetProfilesResponse/>" + new string(' ', 256 * 1024)),
            "Dtd" => CreateAnswer("<!DOCTYPE e [<!ENTITY a \"b\">]><e>&a;</e>"),
            "ExternalDtd" => CreateAnswer($"<!DOCTYPE e SYSTEM \"{other.DeviceAddress}\"><e/>"),
            "Deep" => CreateAnswer(string.Concat(Enumerable.Repeat("<a>", 35_000)) + string.Concat(Enumerable.Repeat("</a>", 35_000))),
            "Text" => CreateAnswer($"{Username} {Password}"),
            "Empty" => CreateAnswer(""),
            _ => TestOnvifServer.CreateAnswer("<GetCapabilitiesResponse/>")
        };
        await using var server = CreateServer(action => action == "GetProfiles" ? instead : null);

        // Act
        var failure = await GetFailureAsync(server);

        // Assert
        Assert.Equal(GetMessage(server, problem), failure.Message);
        Assert.Equal(problem == "refused the login.", failure.IsLoginRefused);
        Assert.Empty(other.ReceivedRequests);

        static TestOnvifServer.Answer CreateAnswer(string text) => new(HttpStatusCode.OK, Encoding.UTF8.GetBytes(text));
    }

    [Fact]
    public async Task WhenAnAddressIsNestedDeeply_ThenTheAnswerIsRefused()
    {
        // Arrange: the address is usable, so only the depth can be the reason.
        var address = Nest("http://127.0.0.2:80/onvif/media_service");
        await using var server = CreateServer(action => action == "GetCapabilities"
            ? TestOnvifServer.CreateAnswer($"<GetCapabilitiesResponse><Capabilities><Media><XAddr>{address}</XAddr></Media></Capabilities></GetCapabilitiesResponse>")
            : null);

        // Act
        var failure = await GetFailureAsync(server);

        // Assert
        Assert.Equal(GetMessage(server, Unreadable), failure.Message);
        Assert.Equal("GetCapabilities", server.ReceivedRequests[^1].Action);
    }

    [Fact]
    public async Task WhenAnAnswerIsAsLargeAsAllowed_ThenItIsRead()
    {
        // Arrange
        var answer = TestOnvifServer.CreateAnswer("<GetProfilesResponse/>");
        var padding = new byte[256 * 1024 - answer.Body.Length];
        padding.AsSpan().Fill((byte)' ');
        await using var server = CreateServer(action => action == "GetProfiles" ? answer with { Body = [.. answer.Body, .. padding] } : null);

        // Act
        var profiles = await ReadAsync(server);

        // Assert
        Assert.Empty(profiles);
    }

    [Theory]
    [InlineData("GetSystemDateAndTime")]
    [InlineData("GetProfiles")]
    public async Task WhenTheCameraDoesNotAnswer_ThenReadingEndsAfter10Seconds(string action)
    {
        // Arrange
        await using var server = new TestOnvifServer { Username = Username, Password = Password, Profiles = Profiles, Ignores = action };
        var timeProvider = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var reading = ReadAsync(server, timeProvider: timeProvider);
        await AsyncTestHelpers.WaitUntilAsync(() => server.ReceivedRequests.LastOrDefault()?.Action == action);

        // Act
        timeProvider.Advance(TimeSpan.FromSeconds(9.9));
        var isWaiting = !reading.IsCompleted;
        timeProvider.Advance(TimeSpan.FromSeconds(0.1));

        // Assert
        Assert.True(isWaiting);
        var failure = await Assert.ThrowsAsync<CameraException>(() => reading);
        Assert.Equal(GetMessage(server, "did not answer."), failure.Message);
        AssertIsPrivate(failure);
    }

    [Fact]
    public async Task WhenNothingListens_ThenTheMessageSaysThatTheCameraDidNotAnswer()
    {
        // Arrange
        var port = LoopbackPorts.GetFreePort();
        var client = new OnvifClient(new Uri($"http://127.0.0.1:{port}/onvif/device_service"), Username, Password, TimeProvider.System);

        // Act
        var failure = await Assert.ThrowsAsync<CameraException>(() => client.GetMediaProfilesAsync(CancellationToken.None));

        // Assert
        Assert.Equal($"The camera at 127.0.0.1:{port} did not answer.", failure.Message);
    }

    [Fact]
    public async Task WhenTheAnswerIsNoHttp_ThenTheMessageSaysThatItCannotBeRead()
    {
        // Arrange
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var client = new OnvifClient(new Uri($"http://127.0.0.1:{port}/onvif/device_service"), null, null, TimeProvider.System);

        // Act
        var reading = client.GetMediaProfilesAsync(CancellationToken.None);
        using var connection = await listener.AcceptTcpClientAsync();
        await connection.GetStream().WriteAsync(Encoding.ASCII.GetBytes($"RTSP/1.0 400 {Username}\r\n\r\n"));
        var failure = await Assert.ThrowsAsync<CameraException>(() => reading.WaitAsync(TestTimeouts.Default));

        // Assert
        Assert.Equal($"The camera at 127.0.0.1:{port} {Unreadable}", failure.Message);
        AssertIsPrivate(failure);
    }

    [Fact]
    public async Task WhenReadingIsCanceled_ThenItEndsAtOnce()
    {
        // Arrange
        await using var server = new TestOnvifServer { Ignores = "GetCapabilities" };
        using var cancellation = new CancellationTokenSource();
        var reading = ReadAsync(server, cancellationToken: cancellation.Token);
        await AsyncTestHelpers.WaitUntilAsync(() => server.ReceivedRequests.Count == 1);

        // Act
        await cancellation.CancelAsync();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reading);
    }

    [Theory]
    [InlineData("")]
    [InlineData("/onvif/media_service")]
    [InlineData("ftp://127.0.0.1/onvif/media_service")]
    [InlineData("https://127.0.0.1/onvif/media_service")]
    public async Task WhenTheMediaServiceHasNoUsableAddress_ThenTheMessageSaysSo(string address)
    {
        // Arrange
        await using var server = new TestOnvifServer { MediaAddress = address };

        // Act
        var failure = await GetFailureAsync(server, null, null);

        // Assert
        Assert.Equal(GetMessage(server, "sent an address that cannot be used."), failure.Message);
    }

    [Theory]
    [InlineData("rtsp://viewer:secret@127.0.0.2:8554/live#part", "rtsp://127.0.0.1:8554/live")]
    [InlineData("rtsp://127.0.0.2/a b?name=\"c\"", "rtsp://127.0.0.1/a%20b?name=%22c%22")]
    [InlineData("rtsp:0@127.0.0.2/live", null)]
    [InlineData("rtsp://127.0.0.2/live@home", null)]
    [InlineData("rtsps://127.0.0.2/live", null)]
    [InlineData("http://127.0.0.2/live", null)]
    [InlineData("/live", null)]
    [InlineData("", null)]
    public async Task WhenAStreamAddressIsUnusual_ThenOnlyItsPortAndPathAreUsedOrItIsRefused(string address, string? expected)
    {
        // Arrange
        await using var server = new TestOnvifServer { Profiles = [new("main", "H264", 640, 360, address)] };

        // Act
        var reading = ReadAsync(server);

        // Assert
        if (expected is not null)
        {
            Assert.Equal(expected, Assert.Single(await reading).StreamUrl?.AbsoluteUri);
        }
        else
        {
            var failure = await Assert.ThrowsAsync<CameraException>(() => reading);
            Assert.Equal(GetMessage(server, "sent an address that cannot be used."), failure.Message);
        }
    }

    [Fact]
    public async Task WhenAStreamAddressIsLongerThan2Kilobytes_ThenItIsRefused()
    {
        // Arrange
        await using var server = new TestOnvifServer { Profiles = [new("main", "H264", 640, 360, "rtsp://127.0.0.2/".PadRight(2049, 'x'))] };

        // Act
        var failure = await GetFailureAsync(server, null, null);

        // Assert
        Assert.Equal(GetMessage(server, "sent an address that cannot be used."), failure.Message);
    }

    private static TestOnvifServer CreateServer(Func<string, TestOnvifServer.Answer?>? answerInstead = null) =>
        new() { Username = Username, Password = Password, Profiles = Profiles, AnswerInstead = answerInstead };

    /// <summary>Reads the profiles with the login of the server.</summary>
    private static Task<OnvifMediaProfile[]> ReadAsync(
        TestOnvifServer server, TimeProvider? timeProvider = null, CancellationToken cancellationToken = default) =>
        ReadAsync(server, server.Username, server.Password, timeProvider, cancellationToken);

    private static async Task<OnvifMediaProfile[]> ReadAsync(
        TestOnvifServer server, string? username, string? password, TimeProvider? timeProvider, CancellationToken cancellationToken)
    {
        var client = new OnvifClient(server.DeviceAddress, username, password, timeProvider ?? TimeProvider.System);
        return await client.GetMediaProfilesAsync(cancellationToken).WaitAsync(TestTimeouts.Default, CancellationToken.None);
    }

    private static async Task<CameraException> GetFailureAsync(TestOnvifServer server, string? username = Username, string? password = Password)
    {
        var failure = await Assert.ThrowsAsync<CameraException>(() => ReadAsync(server, username, password, null, CancellationToken.None));
        AssertIsPrivate(failure);
        return failure;
    }

    [AssertionMethod]
    private static void AssertIsPrivate(CameraException failure) =>
        Assert.All([Username, Password, SecretPath], secret => Assert.DoesNotContain(secret, failure.ToString(), StringComparison.Ordinal));

    /// <summary>Puts the text below more elements than an answer may have, but few enough for every stack.</summary>
    private static string Nest(string text) =>
        string.Concat(Enumerable.Repeat("<a>", 40)) + text + string.Concat(Enumerable.Repeat("</a>", 40));

    private static string GetMessage(TestOnvifServer server, string problem) => $"The camera at 127.0.0.1:{server.Port} {problem}";
}
