using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using HomeBlaze.Cameras.Abstractions;
using HomeBlaze.Cameras.Components.Streaming;
using HomeBlaze.Cameras.Components.Tests.LiveVideo;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.RtspCameras;
using Namotion.Devices.RtspCameras.Tests.Testing;
using Namotion.Interceptor.Testing;
using Xunit;

namespace HomeBlaze.Cameras.Components.Tests.Streaming;

public class CameraStreamHandlerTests
{
    private static readonly byte[] Unit = [0x65, 1, 2, 3];

    [Theory]
    [InlineData("Video", "ball-high.h264", "video/mp4; codecs=\"avc1.64")]
    [InlineData("Video?resolution=full", "ball-high.h264", "video/mp4; codecs=\"avc1.64")]
    [InlineData("Video?resolution=low", "ball-baseline.h264", "video/mp4; codecs=\"avc1.42")]
    public async Task WhenCameraIsWatched_ThenItsPicturesArriveWithTheirTimes(string path, string fixture, string contentType)
    {
        // Arrange
        await using var source = new TestRtspServer();
        var camera = new RtspCamera(NullLogger<RtspCamera>.Instance) { StreamUrl = source.Url.AbsoluteUri, LowResolutionStreamUrl = source.LowResolutionUrl.AbsoluteUri };
        await camera.StartAsync(CancellationToken.None);
        await using var server = await CameraStreamTestServer.StartAsync(camera);

        // Act
        using var client = await CameraStreamTestClient.ConnectAsync(server, path);
        var start = await client.ReadStartAsync();
        var fragments = new List<VideoFragment>();
        while (fragments.Count < 20)
        {
            fragments.Add(await client.ReadFragmentAsync());
        }

        // Assert
        Assert.StartsWith(contentType, start.ContentType, StringComparison.Ordinal);
        Assert.EndsWith("\"", start.ContentType, StringComparison.Ordinal);
        Assert.Equal("ftyp", Encoding.ASCII.GetString(start.Header, 4, 4));

        var pictures = H264Fixture.LoadPictures(fixture);
        Assert.Equal(pictures.Take(20).Select(units => units.Where(unit => (unit[0] & 0x1F) is 1 or 5)), fragments.Select(fragment => fragment.Units));
        Assert.Equal(Enumerable.Range(0, 20).Select(index => (index + 1, index * 6000L, 6000, index % 15 == 0)),
            fragments.Select(fragment => (fragment.SequenceNumber, fragment.DecodeTime, fragment.Duration, fragment.IsKeyFrame)));
        await camera.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task WhenVideoPauses_ThenTheTimesStartAtZeroAndHaveNoGap()
    {
        // Arrange
        var video = new TestVideoProvider();
        await using var server = await CameraStreamTestServer.StartAsync(video);
        using var client = await CameraStreamTestClient.ConnectAsync(server);
        await client.ReadStartAsync();

        // Act, with a connection that was lost for a minute
        foreach (var milliseconds in new[] { 500_000, 500_040, 560_040, 560_120 })
        {
            video.Send(Unit, TimeSpan.FromMilliseconds(milliseconds));
        }

        // Assert
        var fragments = new[] { await client.ReadFragmentAsync(), await client.ReadFragmentAsync(), await client.ReadFragmentAsync() };
        Assert.Equal([(0, 3600), (3600, 90000), (93600, 7200)], fragments.Select(fragment => (fragment.DecodeTime, fragment.Duration)));
    }

    [Fact]
    public async Task WhenRequestIsNoWebSocket_ThenItIsABadRequest()
    {
        // Arrange
        await using var server = await CameraStreamTestServer.StartAsync(new TestVideoProvider());
        using var client = new HttpClient();

        // Act
        using var response = await client.GetAsync(new Uri(server.Origin + "/camera-streams/Video"));

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("Video", "", HttpStatusCode.Forbidden)]
    [InlineData("Video", "null", HttpStatusCode.Forbidden)]
    [InlineData("Video", "http://example.com", HttpStatusCode.Forbidden)]
    [InlineData("Video", "http://127.0.0.1:1", HttpStatusCode.Forbidden)]
    [InlineData("Missing", "", HttpStatusCode.Forbidden)]
    [InlineData("Broken/Camera", "http://example.com", HttpStatusCode.Forbidden)]
    [InlineData("Missing", null, HttpStatusCode.NotFound)]
    [InlineData("Garage", null, HttpStatusCode.NotFound)]
    [InlineData("", null, HttpStatusCode.NotFound)]
    [InlineData("Video?resolution=huge", null, HttpStatusCode.BadRequest)]
    public async Task WhenRequestIsRefused_ThenItEndsWithTheStatusBeforeTheSocketOpens(string path, string? origin, HttpStatusCode expected)
    {
        // Arrange
        await using var server = await CameraStreamTestServer.StartAsync(new TestVideoProvider());
        using var client = new CameraStreamTestClient(server, path, origin);

        // Act
        await Assert.ThrowsAsync<WebSocketException>(client.ConnectAsync);

        // Assert
        Assert.Equal(expected, client.Socket.HttpStatusCode);
    }

    [Fact]
    public async Task WhenPathHasEscapedCharacters_ThenTheyAreDecodedOnce()
    {
        // Arrange
        await using var server = await CameraStreamTestServer.StartAsync(new TestVideoProvider());
        using var client = new CameraStreamTestClient(server, $"Rooms/{Uri.EscapeDataString(CameraStreamTestServer.SpecialKey)}");

        // Act
        await client.ConnectAsync();

        // Assert
        Assert.Equal(WebSocketState.Open, client.Socket.State);
    }

    [Fact]
    public async Task WhenTheLatestImageOfTheCameraIsHidden_ThenItsVideoIsAnsweredAsMissing()
    {
        // Arrange
        var camera = new TestLiveCamera();
        await using var server = await CameraStreamTestServer.StartAsync(camera);
        server.Permissions.CannotRead.Add(TestSubjects.GetMember(camera, nameof(ICameraState.LatestImage)));
        using var client = new CameraStreamTestClient(server);

        // Act
        await Assert.ThrowsAsync<WebSocketException>(client.ConnectAsync);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, client.Socket.HttpStatusCode);
    }

    [Fact]
    public async Task WhenTheVideoIsHidden_ThenItIsAnsweredAsMissingAndNotOpened()
    {
        // Arrange
        var video = new TestVideoProvider();
        await using var server = await CameraStreamTestServer.StartAsync(video);
        server.Permissions.NotReadable.Add(video);
        using var client = new CameraStreamTestClient(server);

        // Act
        await Assert.ThrowsAsync<WebSocketException>(client.ConnectAsync);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, client.Socket.HttpStatusCode);
        Assert.Equal(0, video.OpenCount);
    }

    [Fact]
    public async Task WhenTheVideoIsHiddenWhileItIsOpened_ThenTheReasonOfAFailureIsNotSent()
    {
        // Arrange
        var video = new TestVideoProvider();
        await using var server = await CameraStreamTestServer.StartAsync(video);
        video.Opening = _ =>
        {
            server.Permissions.NotReadable.Add(video);
            throw new InvalidOperationException("The camera refused the login.");
        };

        // Act
        using var client = await CameraStreamTestClient.ConnectAsync(server);

        // Assert
        var (type, _) = await client.ReadAsync();
        Assert.Equal((WebSocketMessageType.Close, WebSocketCloseStatus.PolicyViolation), (type, client.Socket.CloseStatus));
    }

    [Fact]
    public async Task WhenTheVideoIsHiddenWhileItIsWatched_ThenItEndsBeforeTheNextPicture()
    {
        // Arrange
        var video = new TestVideoProvider();
        await using var server = await CameraStreamTestServer.StartAsync(video, new CameraStreamHandler { AccessCheckInterval = TimeSpan.Zero });
        using var client = await CameraStreamTestClient.ConnectAsync(server);
        await client.ReadStartAsync();
        video.Send(Unit);
        video.Send(Unit);
        await client.ReadFragmentAsync();

        // Act
        server.Permissions.NotReadable.Add(video);
        video.Send(Unit);

        // Assert
        var (type, _) = await client.ReadAsync();
        Assert.Equal((WebSocketMessageType.Close, WebSocketCloseStatus.PolicyViolation), (type, client.Socket.CloseStatus));
        await AsyncTestHelpers.WaitUntilAsync(() => video.ViewerCount == 0);
        Assert.Empty(server.Problems);
    }

    [Theory]
    [InlineData("http://home.example", "home.example")]
    [InlineData("https://home.example", "HOME.example")]
    [InlineData("https://home.example", "home.example:443")]
    [InlineData("http://home.example", "home.example:80")]
    [InlineData("https://home.example:8443", "home.example:8443")]
    [InlineData("https://xn--bcher-kva.example", "xn--bcher-kva.example")]
    [InlineData("http://[::1]:8080", "[::1]:8080")]
    [InlineData("http://[::ffff:c0a8:101]", "[::ffff:c0a8:101]")]
    public async Task WhenPageIsFromTheSameSite_ThenTheSocketOpens(string origin, string host)
    {
        // Arrange
        await using var server = await CameraStreamTestServer.StartAsync(new TestVideoProvider());
        using var client = new CameraStreamTestClient(server, origin: origin, host: host);

        // Act
        await client.ConnectAsync();

        // Assert
        await client.ReadStartAsync();
    }

    [Theory]
    [InlineData("http://home.example:8080", "home.example")]
    [InlineData("http://home.example", "home.example:443")]
    [InlineData("http://home.example.evil.example", "home.example")]
    [InlineData("http://home.example@evil.example", "home.example")]
    [InlineData("chrome-extension://home", "home")]
    [InlineData("file://", "")]
    [InlineData("null", "null")]
    public async Task WhenPageIsFromAnotherSite_ThenItIsForbidden(string origin, string host)
    {
        // Arrange
        await using var server = await CameraStreamTestServer.StartAsync(new TestVideoProvider());

        // Act
        var status = await RequestAsync(server, host, origin);

        // Assert
        Assert.Equal("HTTP/1.1 403 Forbidden", status);
    }

    [Theory]
    [InlineData("http://home.example", "http://evil.example")]
    [InlineData("http://evil.example", "http://home.example")]
    public async Task WhenThereAreTwoOrigins_ThenItIsForbidden(string first, string second)
    {
        // Arrange
        await using var server = await CameraStreamTestServer.StartAsync(new TestVideoProvider());

        // Act
        var status = await RequestAsync(server, "home.example", first, second);

        // Assert
        Assert.Equal("HTTP/1.1 403 Forbidden", status);
    }

    [Fact]
    public async Task WhenBrowserUsesHttp2_ThenTheVideoPlays()
    {
        // Arrange
        var video = new TestVideoProvider();
        await using var server = await CameraStreamTestServer.StartAsync(video, protocols: HttpProtocols.Http2);

        // Act
        using var client = await CameraStreamTestClient.ConnectAsync(server, version: HttpVersion.Version20);
        await client.ReadStartAsync();
        video.Send(Unit);
        video.Send(Unit);

        // Assert
        Assert.Equal([Unit], (await client.ReadFragmentAsync()).Units);
    }

    [Theory]
    [InlineData(typeof(CameraException))]
    [InlineData(typeof(InvalidOperationException))]
    [InlineData(typeof(TimeoutException))]
    [InlineData(typeof(TaskCanceledException))]
    public async Task WhenVideoCannotBeOpened_ThenTheReasonArrivesBeforeTheSocketCloses(Type exceptionType)
    {
        // Arrange, with a reason that is too long for a close message
        const string message = "The camera 192.168.1.123:554 sends H.265, which most browsers cannot play. Please change the video format to H.264 in the app of the camera.";
        var video = new TestVideoProvider { Opening = _ => throw (Exception)Activator.CreateInstance(exceptionType, message, null)! };
        await using var server = await CameraStreamTestServer.StartAsync(video);

        // Act
        using var client = await CameraStreamTestClient.ConnectAsync(server);
        var (type, reason) = await client.ReadAsync();
        var (nextType, _) = await client.ReadAsync();

        // Assert
        Assert.Equal((WebSocketMessageType.Text, message), (type, Encoding.UTF8.GetString(reason)));
        Assert.Equal((WebSocketMessageType.Close, WebSocketCloseStatus.InternalServerError), (nextType, client.Socket.CloseStatus));
        await client.CloseAsync();
        await server.StopAsync();
        Assert.Empty(server.Problems);
    }

    [Fact]
    public async Task WhenVideoIsNotH264_ThenTheReasonArrivesBeforeTheSocketCloses()
    {
        // Arrange
        var video = new TestVideoProvider { Codec = "hvc1.1.6.L93.B0" };
        await using var server = await CameraStreamTestServer.StartAsync(video);

        // Act
        using var client = await CameraStreamTestClient.ConnectAsync(server);
        var (type, reason) = await client.ReadAsync();
        var (nextType, _) = await client.ReadAsync();

        // Assert
        Assert.Equal((WebSocketMessageType.Text, "Only H.264 video can be played."), (type, Encoding.UTF8.GetString(reason)));
        Assert.Equal((WebSocketMessageType.Close, WebSocketCloseStatus.InvalidMessageType), (nextType, client.Socket.CloseStatus));
        await client.CloseAsync();
        await server.StopAsync();
        Assert.Equal(0, video.ViewerCount);
        Assert.Empty(server.Problems);
    }

    [Fact]
    public async Task WhenReasonIsVeryLong_ThenItsStartArrives()
    {
        // Arrange
        var video = new TestVideoProvider { Opening = _ => throw new CameraException(new string('a', 100_000)) };
        await using var server = await CameraStreamTestServer.StartAsync(video);

        // Act
        using var client = await CameraStreamTestClient.ConnectAsync(server);
        var (_, reason) = await client.ReadAsync();

        // Assert
        Assert.Equal(new string('a', 300) + "…", Encoding.UTF8.GetString(reason));
    }

    [Fact]
    public async Task WhenBrowserLeavesAndTheOpeningThenFails_ThenThatIsNoProblem()
    {
        // Arrange
        var opening = new TaskCompletionSource();
        var video = new TestVideoProvider
        {
            Opening = async cancellationToken =>
            {
                opening.SetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                throw new TimeoutException("The camera did not answer.");
            }
        };
        await using var server = await CameraStreamTestServer.StartAsync(video);
        using var client = await CameraStreamTestClient.ConnectAsync(server);
        await opening.Task.WaitAsync(TestTimeouts.Default);

        // Act
        await client.CloseAsync();

        // Assert
        await server.StopAsync();
        Assert.Empty(server.Problems);
    }

    [Fact]
    public async Task WhenVideoEnds_ThenTheSocketCloses()
    {
        // Arrange
        var video = new TestVideoProvider();
        await using var server = await CameraStreamTestServer.StartAsync(video);
        using var client = await CameraStreamTestClient.ConnectAsync(server);
        await client.ReadStartAsync();

        // Act
        video.End();
        var (type, _) = await client.ReadAsync();

        // Assert
        Assert.Equal((WebSocketMessageType.Close, WebSocketCloseStatus.NormalClosure), (type, client.Socket.CloseStatus));
        Assert.Equal(0, video.ViewerCount);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task WhenBrowserLeaves_ThenTheViewerIsReleasedWithoutAProblem(bool isAborted, bool isOpening)
    {
        // Arrange
        var openingCount = 0;
        var endedCount = 0;
        var video = new TestVideoProvider
        {
            Opening = async cancellationToken =>
            {
                Interlocked.Increment(ref openingCount);
                try
                {
                    await Task.Delay(isOpening ? Timeout.InfiniteTimeSpan : TimeSpan.Zero, cancellationToken);
                }
                finally
                {
                    Interlocked.Increment(ref endedCount);
                }
            }
        };
        await using var server = await CameraStreamTestServer.StartAsync(video);
        using var client = await CameraStreamTestClient.ConnectAsync(server);
        await AsyncTestHelpers.WaitUntilAsync(() => Volatile.Read(ref openingCount) == 1);
        if (!isOpening)
        {
            await client.ReadStartAsync();
        }

        // Act
        if (isAborted)
        {
            client.Socket.Abort();
        }
        else
        {
            await client.CloseAsync();
        }

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => Volatile.Read(ref endedCount) == 1 && video.ViewerCount == 0);
        await server.StopAsync();
        Assert.Empty(server.Problems);
    }

    [Fact]
    public async Task WhenOneBrowserStopsReading_ThenItIsClosedAndAnotherGetsEveryPicture()
    {
        // Arrange
        var video = new TestVideoProvider();
        await using var server = await CameraStreamTestServer.StartAsync(video, new CameraStreamHandler { SendTimeout = TimeSpan.FromSeconds(2), KeepAliveInterval = Timeout.InfiniteTimeSpan });
        using var slow = await CameraStreamTestClient.ConnectAsync(server);
        using var client = await CameraStreamTestClient.ConnectAsync(server);
        await slow.ReadStartAsync();
        await client.ReadStartAsync();
        var unit = new byte[1024 * 1024];
        video.Send(unit);

        // Act
        var count = 0;
        using var timeout = new CancellationTokenSource(TestTimeouts.Default);
        while (video.ViewerCount == 2)
        {
            timeout.Token.ThrowIfCancellationRequested();
            video.Send(unit);
            Assert.Equal(++count, (await client.ReadFragmentAsync()).SequenceNumber);
        }

        // Assert
        await Assert.ThrowsAsync<WebSocketException>(async () =>
        {
            while (true)
            {
                await slow.ReadAsync();
            }
        });
        video.Send(unit);
        Assert.Equal(count + 1, (await client.ReadFragmentAsync()).SequenceNumber);
        Assert.Empty(server.Problems);
    }

    [Fact]
    public async Task WhenBrowserAnswersPings_ThenItStaysConnectedWithoutPictures()
    {
        // Arrange, with a connection of its own instead of a client that hides the pings
        var video = new TestVideoProvider();
        await using var server = await CameraStreamTestServer.StartAsync(video, new CameraStreamHandler { KeepAliveInterval = TimeSpan.FromMilliseconds(50) });
        using var client = new HttpClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, server.Origin + "/camera-streams/Video")
        {
            Headers =
            {
                { "Connection", "Upgrade" },
                { "Upgrade", "websocket" },
                { "Origin", server.Origin },
                { "Sec-WebSocket-Version", "13" },
                { "Sec-WebSocket-Key", Convert.ToBase64String(new byte[16]) }
            }
        };
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        await using var connection = await response.Content.ReadAsStreamAsync();

        // Act, where a ping only comes after the one before was answered
        var pingCount = 0;
        using var timeout = new CancellationTokenSource(TestTimeouts.Default);
        while (pingCount < 3)
        {
            var (type, data) = await ReadFrameAsync();
            if (type == 9)
            {
                pingCount++;
                byte[] pong = [0x8A, (byte)(0x80 | data.Length), 0, 0, 0, 0, .. data]; // Masked with zeros
                await connection.WriteAsync(pong, timeout.Token);
            }
        }

        // Assert
        Assert.Equal(1, video.ViewerCount);

        async Task<(int Type, byte[] Data)> ReadFrameAsync()
        {
            var header = new byte[2];
            await connection.ReadExactlyAsync(header, timeout.Token);
            var length = (int)header[1];
            if (length == 126)
            {
                await connection.ReadExactlyAsync(header.AsMemory(), timeout.Token);
                length = BinaryPrimitives.ReadUInt16BigEndian(header);
            }

            var data = new byte[length];
            await connection.ReadExactlyAsync(data, timeout.Token);
            return (header[0] & 0x0F, data);
        }
    }

    [Fact]
    public async Task WhenBrowserAnswersNoPing_ThenTheViewerIsReleased()
    {
        // Arrange
        var video = new TestVideoProvider();
        await using var server = await CameraStreamTestServer.StartAsync(video,
            new CameraStreamHandler { KeepAliveInterval = TimeSpan.FromMilliseconds(50), KeepAliveTimeout = TimeSpan.FromMilliseconds(50) });

        // Act
        using var client = await CameraStreamTestClient.ConnectAsync(server);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => video.OpenCount == 1 && video.ViewerCount == 0);
        await server.StopAsync();
        Assert.Empty(server.Problems);
    }

    [Fact]
    public async Task WhenApplicationStops_ThenTheSocketClosesWithThatStatus()
    {
        // Arrange
        var video = new TestVideoProvider();
        await using var server = await CameraStreamTestServer.StartAsync(video);
        using var client = await CameraStreamTestClient.ConnectAsync(server);
        await client.ReadStartAsync();

        // Act
        var stopping = server.StopAsync();
        var (type, _) = await client.ReadAsync();
        await client.CloseAsync();
        await stopping.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal((WebSocketMessageType.Close, WebSocketCloseStatus.EndpointUnavailable), (type, client.Socket.CloseStatus));
        Assert.Equal(0, video.ViewerCount);
        Assert.Empty(server.Problems);
    }

    [Fact]
    public async Task WhenApplicationStopsAndBrowserDoesNotAnswer_ThenTheRequestEnds()
    {
        // Arrange
        var video = new TestVideoProvider();
        await using var server = await CameraStreamTestServer.StartAsync(video,
            new CameraStreamHandler { KeepAliveInterval = Timeout.InfiniteTimeSpan, CloseTimeout = TimeSpan.FromMilliseconds(50) });
        using var client = await CameraStreamTestClient.ConnectAsync(server);
        await client.ReadStartAsync();

        // Act
        await server.StopAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(0, video.ViewerCount);
        Assert.Empty(server.Problems);
    }

    [Fact]
    public async Task WhenApplicationStopsWhileAPictureCannotBeSent_ThenTheRequestEnds()
    {
        // Arrange
        var video = new TestVideoProvider();
        await using var server = await CameraStreamTestServer.StartAsync(video,
            new CameraStreamHandler { KeepAliveInterval = Timeout.InfiniteTimeSpan, SendTimeout = Timeout.InfiniteTimeSpan });
        using var client = await CameraStreamTestClient.ConnectAsync(server);
        await client.ReadStartAsync();
        video.Send(new byte[32 * 1024 * 1024]); // More than the system buffers
        video.Send(Unit); // The first picture is sent when this one was read
        await AsyncTestHelpers.WaitUntilAsync(() => video.IsEverythingRead);

        // Act
        await server.StopAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(0, video.ViewerCount);
        Assert.Empty(server.Problems);
    }

    /// <summary>Asks for the video with exactly these headers and returns the first line of the answer.</summary>
    private static async Task<string?> RequestAsync(CameraStreamTestServer server, string host, params string[] origins)
    {
        using var timeout = new CancellationTokenSource(TestTimeouts.Default);
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, new Uri(server.Origin).Port, timeout.Token);
        string[] lines =
        [
            "GET /camera-streams/Video HTTP/1.1",
            $"Host: {host}",
            .. origins.Select(origin => $"Origin: {origin}"),
            "Connection: Upgrade",
            "Upgrade: websocket",
            "Sec-WebSocket-Version: 13",
            $"Sec-WebSocket-Key: {Convert.ToBase64String(new byte[16])}",
            "",
            ""
        ];
        await client.GetStream().WriteAsync(Encoding.ASCII.GetBytes(string.Join("\r\n", lines)), timeout.Token);
        using var reader = new StreamReader(client.GetStream());
        return await reader.ReadLineAsync(timeout.Token);
    }
}
