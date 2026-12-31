using System.Net;
using System.Net.NetworkInformation;
using System.Text;
using Microsoft.Extensions.Time.Testing;
using Namotion.Devices.RtspCameras.H264;
using Namotion.Devices.RtspCameras.Rtsp;
using Namotion.Devices.RtspCameras.Tests.Testing;
using Namotion.Interceptor.Testing;

namespace Namotion.Devices.RtspCameras.Tests.Rtsp;

public class RtspConnectionTests
{
    private const string Username = "viewer";
    private const string Password = "p@ss/w:örd?";
    private const string PrivatePath = "/private/stream?user=viewer";

    private const string OnlyH264Advice =
        "Only H.264 is supported: change the video format in the app of the camera, or use the address of a stream that sends H.264.";

    private static readonly Dictionary<string, (Func<TestRtspServer> CreateServer, string Problem)> Failures = new()
    {
        ["only basic"] = (
            () => CreateServer(TestRtspServer.BasicChallenge),
            "offers only basic authentication. To allow it, set Authentication of the camera in HomeBlaze to Basic. The password is then sent in readable form."),
        ["no usable login"] = (
            () => CreateServer("Unknown realm=\"viewer\""),
            "sent data that cannot be read."),
        ["H.265"] = (
            () => new TestRtspServer { Path = PrivatePath, EditDescription = description => description.Replace("H264/", "H265/") },
            "sends H.265. " + OnlyH264Advice),
        ["codec with private text"] = (
            () => new TestRtspServer { Path = PrivatePath, EditDescription = description => description.Replace("H264/", "rtsp://host/private/stream/") },
            "sends an unknown video format. " + OnlyH264Advice),
        ["interleaved pictures"] = (
            () => new TestRtspServer { Path = PrivatePath, EditDescription = description => description.Replace("packetization-mode=1", "packetization-mode=2") },
            "sends its video in an order that is not supported."),
        ["no video"] = (
            () => new TestRtspServer { Path = PrivatePath, EditDescription = description => description.Replace("m=video", "m=audio") },
            "sent data that cannot be read."),
        ["Motion JPEG without name"] = (
            () => new TestRtspServer
            {
                Path = PrivatePath,
                EditDescription = description => description.Replace("RTP/AVP 96", "RTP/AVP 26").Replace("a=rtpmap:96 H264/90000\r\n", "")
            },
            "sends Motion JPEG. " + OnlyH264Advice),
        ["UDP"] = (
            () => new TestRtspServer { Path = PrivatePath, Transport = "RTP/AVP;unicast;client_port=5000-5001" },
            "sends its video only over UDP, which is not supported."),
        ["damaged description"] = (
            () => new TestRtspServer { Path = PrivatePath, EditDescription = _ => "/private/stream" },
            "sent data that cannot be read."),
        ["unknown stream"] = (
            () => new TestRtspServer { Path = PrivatePath, AnswerInstead = _ => ["RTSP/1.0 404 /private/stream\r\nCSeq: 1\r\n\r\n"u8.ToArray()] },
            "answered with error 404.")
    };

    public static TheoryData<string> FailureNames => new(Failures.Keys);

    [Fact]
    public async Task WhenCameraNeedsNoLogin_ThenPicturesArrive()
    {
        // Arrange
        await using var server = new TestRtspServer();

        // Act
        await using var connection = await server.OpenAsync();
        var frames = await connection.ReadFramesAsync(20);

        // Assert
        AssertPictures(frames);
        Assert.Equal((640, 360), (connection.Format?.Width, connection.Format?.Height));
        Assert.Empty(server.ReceivedAuthorizations);
    }

    [Fact]
    public async Task WhenDigestCountsRequests_ThenEachRequestHasAHigherCount()
    {
        // Arrange
        await using var server = CreateServer(TestRtspServer.DigestChallenge + ", qop=\"auth\"");

        // Act
        await using var connection = await server.OpenAsync();
        var frames = await connection.ReadFramesAsync(1);

        // Assert
        AssertPictures(frames);
    }

    [Theory]
    [InlineData(RtspAuthentication.Digest)]
    [InlineData(RtspAuthentication.Basic)]
    public async Task WhenDigestIsOfferedAfterBasicInSeparateHeaders_ThenDigestIsUsed(RtspAuthentication authentication)
    {
        // Arrange
        await using var server = CreateServer(TestRtspServer.BasicChallenge, TestRtspServer.DigestChallenge);

        // Act
        await using var connection = await server.OpenAsync(authentication);
        var frames = await connection.ReadFramesAsync(1);

        // Assert
        AssertPictures(frames);
        Assert.NotEmpty(server.ReceivedAuthorizations);
        Assert.All(server.ReceivedAuthorizations, authorization => Assert.StartsWith("Digest ", authorization));
    }

    [Fact]
    public async Task WhenOnlyBasicIsOffered_ThenThrowsAndPasswordIsNeverSent()
    {
        // Arrange
        await using var server = CreateServer(TestRtspServer.BasicChallenge);

        // Act & Assert
        await server.GetFailureAsync();
        Assert.Equal(["DESCRIBE " + server.Url.AbsoluteUri], server.ReceivedRequests);
        Assert.Empty(server.ReceivedAuthorizations);
    }

    [Fact]
    public async Task WhenBasicIsAllowedAndOnlyBasicIsOffered_ThenItIsUsed()
    {
        // Arrange
        await using var server = CreateServer(TestRtspServer.BasicChallenge);
        var login = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes($"{Username}:{Password}"));

        // Act
        await using var connection = await server.OpenAsync(RtspAuthentication.Basic);
        var frames = await connection.ReadFramesAsync(1);

        // Assert
        AssertPictures(frames);
        Assert.All(server.ReceivedAuthorizations, authorization => Assert.Equal(login, authorization));
    }

    [Fact]
    public async Task WhenDigestNamesAlgorithmAndOpaque_ThenLoginNamesThemToo()
    {
        // Arrange
        await using var server = CreateServer(TestRtspServer.DigestChallenge + ", algorithm=SHA-256, opaque=\"5ccc\"");

        // Act
        await using var connection = await server.OpenAsync();

        // Assert
        Assert.NotEmpty(server.ReceivedAuthorizations);
        Assert.All(server.ReceivedAuthorizations, authorization => Assert.EndsWith(", algorithm=SHA-256, opaque=\"5ccc\"", authorization));
    }

    [Fact]
    public async Task WhenPasswordIsWrong_ThenLoginIsRefusedAfterOneAttempt()
    {
        // Arrange
        await using var server = CreateServer(TestRtspServer.DigestChallenge);

        // Act
        var failure = await server.GetFailureAsync(password: "wrong-password");

        // Assert
        Assert.Equal(server.GetMessage("refused the login."), failure.Message);
        Assert.Single(server.ReceivedAuthorizations);
    }

    [Fact]
    public async Task WhenLoginIsNeededButNotConfigured_ThenLoginIsRefused()
    {
        // Arrange
        await using var server = CreateServer(TestRtspServer.DigestChallenge);
        var options = new RtspConnectionOptions(server.Url, null, null, RtspAuthentication.Digest);

        // Act & Assert
        var failure = await Assert.ThrowsAsync<CameraException>(() => RtspConnection.OpenAsync(options, TimeProvider.System, CancellationToken.None));
        Assert.Equal(server.GetMessage("refused the login."), failure.Message);
        Assert.Empty(server.ReceivedAuthorizations);
    }

    [Fact]
    public async Task WhenAddressHasEscapedCharacters_ThenDigestLoginWorks()
    {
        // Arrange
        await using var server = new TestRtspServer
        {
            Path = "/my%20stream/%C3%A4?name=a%26b",
            Username = Username,
            Password = Password
        };

        // Act
        await using var connection = await server.OpenAsync();
        var frames = await connection.ReadFramesAsync(1);

        // Assert
        AssertPictures(frames);
        Assert.Contains($"DESCRIBE rtsp://{server.Url.Authority}/my%20stream/%C3%A4?name=a%26b", server.ReceivedRequests);
    }

    [Fact]
    public async Task WhenFirstOfSeveralVideosIsNotH264_ThenTheOneWithH264IsUsed()
    {
        // Arrange
        const string other = "m=video 0 RTP/AVP 97\r\na=control:track3\r\na=rtpmap:97 H265/90000\r\n";
        await using var server = new TestRtspServer { EditDescription = description => description.Replace("m=video", other + "m=video") };

        // Act
        await using var connection = await server.OpenAsync();

        // Assert
        AssertPictures(await connection.ReadFramesAsync(1));
    }

    [Theory]
    [InlineData("sprop-parameter-sets=Z0I,aM4")]
    [InlineData("sprop-parameter-sets=Z0IA,aM48")]
    public async Task WhenParameterSetsInDescriptionAreDamaged_ThenThoseOfTheVideoAreUsed(string parameterSets)
    {
        // Arrange
        await using var server = new TestRtspServer
        {
            HasParameterSetsInDescription = false,
            EditDescription = description => description.Replace("packetization-mode=1", "packetization-mode=1; " + parameterSets)
        };

        // Act
        await using var connection = await server.OpenAsync();

        // Assert
        AssertPictures(await connection.ReadFramesAsync(1));
    }

    [Fact]
    public async Task WhenTransportIsInLowerCase_ThenChannelIsUsed()
    {
        // Arrange
        await using var server = new TestRtspServer { VideoChannel = 4, Transport = "rtp/avp/tcp; unicast; interleaved=4-5" };

        // Act
        await using var connection = await server.OpenAsync();

        // Assert
        AssertPictures(await connection.ReadFramesAsync(1));
    }

    [Fact]
    public async Task WhenHostIsIPv6_ThenPicturesArrive()
    {
        // Arrange
        if (!NetworkInterface.GetAllNetworkInterfaces().Any(network => network.GetIPProperties().UnicastAddresses.Any(address => address.Address.Equals(IPAddress.IPv6Loopback))))
        {
            return;
        }

        await using var server = new TestRtspServer(IPAddress.IPv6Loopback);

        // Act
        await using var connection = await server.OpenAsync();

        // Assert
        AssertPictures(await connection.ReadFramesAsync(1));
        Assert.StartsWith("rtsp://[::1]:", server.Url.AbsoluteUri);
    }

    [Fact]
    public async Task WhenReportArrivesOnVideoChannel_ThenItIsIgnored()
    {
        // Arrange
        byte[] senderReport = [0x80, 200, 0, 6, .. new byte[8], 24, 0xFF, 0xFF, 0, .. new byte[12]];
        await using var server = new TestRtspServer
        {
            PlayInstead =
            [
                TestRtspServer.CreatePacket([0x65, 0x81, 2], 1),
                TestRtspServer.CreateInterleaved(senderReport),
                TestRtspServer.CreatePacket([0x65, 3, 4], 1),
                TestRtspServer.CreatePacket([0x65, 5, 6], 2)
            ]
        };

        // Act
        await using var connection = await server.OpenAsync();
        var frame = Assert.Single(await connection.ReadFramesAsync(1));

        // Assert
        Assert.Equal([[0x65, 0x81, 2], [0x65, 3, 4]], frame.Slices.Select(slice => slice.ToArray()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenPacketOfAnotherTypeIsNumberedWithTheVideo_ThenItIsNoGapUnlessItIsLost(bool isLost)
    {
        // Arrange
        await using var server = new TestRtspServer
        {
            IsLost = index => isLost && index == 1,
            PlayInstead =
            [
                TestRtspServer.CreatePacket([0x65, 0x81, 2], 1),
                TestRtspServer.CreatePacket([1, 2, 3], 1, type: 107),
                TestRtspServer.CreatePacket([0x65, 3, 4], 1),
                TestRtspServer.CreatePacket([0x65, 0x85, 6], 2),
                TestRtspServer.CreatePacket([0x65, 0x87, 8], 3)
            ]
        };

        // Act
        await using var connection = await server.OpenAsync();
        var frame = Assert.Single(await connection.ReadFramesAsync(1));

        // Assert
        Assert.Equal(isLost ? 2u : 1u, frame.Timestamp);
    }

    [Theory]
    [InlineData("first packets")]
    [InlineData("middle fragment")]
    [InlineData("last packets")]
    public async Task WhenPartOfKeyFrameIsLost_ThenNextKeyFrameIsTheFirstPicture(string lost)
    {
        // Arrange
        var pictures = H264Fixture.LoadPictures("ball-high.h264");
        var packets = H264Fixture.PackFragmented(pictures[0]).ToList();
        var middle = packets.FindIndex(packet => packet[0] == 0x7C && packet[1] == 5); // Neither start nor end
        Func<int, bool> isLost = lost switch
        {
            "first packets" => index => index < packets.Count / 2,
            "middle fragment" => index => index == middle,
            _ => index => index >= packets.Count - 3 && index < packets.Count
        };
        await using var server = new TestRtspServer { IsLost = isLost };

        // Act
        await using var connection = await server.OpenAsync();
        var frame = Assert.Single(await connection.ReadFramesAsync(1));

        // Assert
        Assert.Equal(15 * H264Fixture.TimestampStep, frame.Timestamp);
        Assert.Equal(pictures[15].Where(unit => (unit[0] & 0x1F) == 5), frame.Slices.Select(slice => slice.ToArray()));
    }

    [Fact]
    public async Task WhenCameraHasTwoStreams_ThenEachAddressHasItsOwnVideo()
    {
        // Arrange
        await using var server = new TestRtspServer();
        var options = new RtspConnectionOptions(server.LowResolutionUrl, null, null, RtspAuthentication.Digest);

        // Act
        await using var connection = await server.OpenAsync();
        await using var lowResolutionConnection = await RtspConnection.OpenAsync(options, TimeProvider.System, CancellationToken.None);
        await connection.ReadFramesAsync(1);
        await lowResolutionConnection.ReadFramesAsync(1);

        // Assert
        Assert.StartsWith("avc1.64", connection.Format?.Codec);
        Assert.StartsWith("avc1.42", lowResolutionConnection.Format?.Codec);
        Assert.Equal((2, 2), (server.ConnectionCount, server.OpenConnectionCount));
    }

    [Fact]
    public async Task WhenDescriptionHasNoParameterSets_ThenFormatComesWithTheFirstPicture()
    {
        // Arrange
        await using var server = new TestRtspServer { HasParameterSetsInDescription = false };

        // Act
        await using var connection = await server.OpenAsync();
        var frames = await connection.ReadFramesAsync(1);

        // Assert
        AssertPictures(frames);
        Assert.Equal((640, 360), (connection.Format?.Width, connection.Format?.Height));
    }

    [Fact]
    public async Task WhenOnlyDescriptionHasParameterSets_ThenFormatIsKnownBeforeTheFirstPicture()
    {
        // Arrange
        await using var server = new TestRtspServer { HasParameterSetsInVideo = false };

        // Act
        await using var connection = await server.OpenAsync();
        var format = connection.Format;
        var frames = await connection.ReadFramesAsync(1);

        // Assert
        Assert.Equal((640, 360), (format?.Width, format?.Height));
        AssertPictures(frames);
    }

    [Theory]
    [MemberData(nameof(FailureNames))]
    public async Task WhenAnyFailureHappens_ThenMessageSaysWhyAndHasNoPathUserOrPassword(string name)
    {
        // Arrange
        var (createServer, problem) = Failures[name];
        await using var server = createServer();

        // Act
        var failure = await server.GetFailureAsync();

        // Assert
        Assert.Equal(server.GetMessage(problem), failure.Message);
    }

    [Fact]
    public async Task WhenNobodyListens_ThenCameraDidNotAnswer()
    {
        // Arrange
        var server = new TestRtspServer { Path = PrivatePath };
        var url = server.Url;
        await server.DisposeAsync();
        var options = new RtspConnectionOptions(url, Username, Password, RtspAuthentication.Digest);

        // Act & Assert
        var failure = await Assert.ThrowsAsync<CameraException>(() => RtspConnection.OpenAsync(options, TimeProvider.System, CancellationToken.None));
        Assert.Equal($"The camera at 127.0.0.1:{url.Port} did not answer.", failure.Message);
        Assert.DoesNotContain("private", failure.ToString());
    }

    [Fact]
    public async Task WhenCameraClosesInsteadOfAnswering_ThenCameraDidNotAnswer()
    {
        // Arrange
        TestRtspServer? closingServer = null;
        await using var server = new TestRtspServer
        {
            AnswerInstead = _ =>
            {
                closingServer?.DropConnections();
                return [];
            }
        };
        closingServer = server;

        // Act
        var failure = await server.GetFailureAsync();

        // Assert
        Assert.Equal(server.GetMessage("did not answer."), failure.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenCameraClosesWhilePlaying_ThenReaderEndsAtOnce(bool isReset)
    {
        // Arrange
        await using var server = new TestRtspServer();
        await using var connection = await server.OpenAsync(timeProvider: new FakeTimeProvider());
        await connection.ReadFramesAsync(1);

        // Act
        server.DropConnections(isReset);
        var failure = await connection.ReadToFailureAsync();

        // Assert
        Assert.Equal(server.GetMessage("stopped sending video."), failure.Message);
    }

    [Fact]
    public async Task WhenCameraNeverAnswers_ThenOpeningEndsAfterTenSeconds()
    {
        // Arrange
        var timeProvider = new FakeTimeProvider();
        await using var server = new TestRtspServer { Path = PrivatePath, AnswerInstead = _ => [] };

        // Act
        var opening = Assert.ThrowsAsync<CameraException>(() => server.OpenAsync(timeProvider: timeProvider));
        await AsyncTestHelpers.WaitUntilAsync(() => server.ReceivedRequests.Count == 1);
        var elapsed = await timeProvider.AdvanceUntilCompletedAsync(opening);

        // Assert
        var failure = await opening;
        Assert.Equal(server.GetMessage("did not answer."), failure.Message);
        RtspConnectionTestHelpers.AssertIsPrivate(server, failure);
        Assert.True(elapsed >= TimeSpan.FromSeconds(10));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenCameraGoesSilent_ThenReadingEndsAfterTenSeconds(bool hasSentVideo)
    {
        // Arrange
        var timeProvider = new FakeTimeProvider();
        await using var server = new TestRtspServer { Path = PrivatePath, PlayInstead = hasSentVideo ? [TestRtspServer.CreatePacket([0x65, 0x81, 2], 1)] : [] };
        await using var connection = await server.OpenAsync(timeProvider: timeProvider);

        // Act
        var reading = connection.ReadToFailureAsync();
        var elapsed = await timeProvider.AdvanceUntilCompletedAsync(reading);

        // Assert
        var failure = await reading;
        Assert.Equal(server.GetMessage("stopped sending video."), failure.Message);
        RtspConnectionTestHelpers.AssertIsPrivate(server, failure);
        Assert.True(elapsed >= TimeSpan.FromSeconds(10));
        await AsyncTestHelpers.WaitUntilAsync(() => server.OpenConnectionCount == 0);
    }

    [Theory]
    [InlineData(60)]
    [InlineData(30)]
    public async Task WhenVideoPlays_ThenKeepAliveIsSentBeforeHalfOfTheSessionTimeout(int timeoutSeconds)
    {
        // Arrange
        var timeProvider = new FakeTimeProvider();
        await using var server = new TestRtspServer { SessionTimeoutSeconds = timeoutSeconds };
        await using var connection = await server.OpenAsync(timeProvider: timeProvider);

        // Act
        await AdvanceWhilePlayingAsync(connection, timeProvider, timeoutSeconds / 2 - 1);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => server.ReceivedRequests.Any(request => request.StartsWith("OPTIONS ")));
        await connection.ReadFramesAsync(1);
    }

    [Fact]
    public async Task WhenCameraWantsNewLoginDuringPlay_ThenKeepAliveIsRepeatedWithIt()
    {
        // Arrange
        var timeProvider = new FakeTimeProvider();
        await using var server = CreateServer(TestRtspServer.DigestChallenge);
        await using var connection = await server.OpenAsync(timeProvider: timeProvider);
        server.Challenges = ["Digest realm=\"Camera\", nonce=\"changed\""];

        // Act
        await AdvanceWhilePlayingAsync(connection, timeProvider, 29);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => server.ReceivedAuthorizations[^1].Contains("nonce=\"changed\""));
        await connection.ReadFramesAsync(1);
    }

    [Fact]
    public async Task WhenPasswordChangesDuringPlay_ThenVideoContinuesWithoutFurtherKeepAlive()
    {
        // Arrange
        var timeProvider = new FakeTimeProvider();
        await using var server = CreateServer(TestRtspServer.DigestChallenge);
        await using var connection = await server.OpenAsync(timeProvider: timeProvider);
        server.Password = "changed";

        // Act
        await AdvanceWhilePlayingAsync(connection, timeProvider, 24);
        await AsyncTestHelpers.WaitUntilAsync(() => CountKeepAlives() == 2); // With the kept login and with a new one
        await AdvanceWhilePlayingAsync(connection, timeProvider, 48);

        // Assert
        await Assert.ThrowsAsync<TimeoutException>(() => AsyncTestHelpers.WaitUntilAsync(() => CountKeepAlives() > 2, TimeSpan.FromMilliseconds(500)));
        await connection.ReadFramesAsync(1);

        int CountKeepAlives() => server.ReceivedRequests.Count(request => request.StartsWith("OPTIONS "));
    }

    [Fact]
    public async Task WhenKeepAliveWasRefused_ThenLoginIsNotSentAgainAtDisposal()
    {
        // Arrange
        var timeProvider = new FakeTimeProvider();
        await using var server = CreateServer(TestRtspServer.DigestChallenge);
        await using var connection = await server.OpenAsync(timeProvider: timeProvider);
        server.Password = "changed";
        await AdvanceWhilePlayingAsync(connection, timeProvider, 24);
        await AsyncTestHelpers.WaitUntilAsync(() => server.ReceivedRequests.Count(request => request.StartsWith("OPTIONS ")) == 2);
        await connection.ReadFramesAsync(15); // So that the last refusal has arrived as well

        // Act
        await connection.DisposeAsync();

        // Assert
        Assert.DoesNotContain(server.ReceivedRequests, request => request.StartsWith("TEARDOWN "));
    }

    [Fact]
    public async Task WhenKeepAliveIsAnsweredWithError_ThenVideoAndKeepAliveContinue()
    {
        // Arrange
        var timeProvider = new FakeTimeProvider();
        var sequence = 3; // DESCRIBE, SETUP and PLAY come before
        await using var server = new TestRtspServer
        {
            SessionTimeoutSeconds = 10,
            AnswerInstead = method => method == "OPTIONS" ? [Encoding.ASCII.GetBytes($"RTSP/1.0 501 Not Implemented\r\nCSeq: {++sequence}\r\n\r\n")] : null
        };
        await using var connection = await server.OpenAsync(timeProvider: timeProvider);

        // Act & Assert
        await AdvanceWhilePlayingAsync(connection, timeProvider, 4);
        await AsyncTestHelpers.WaitUntilAsync(() => server.ReceivedRequests.Count(request => request.StartsWith("OPTIONS ")) == 1);
        await connection.ReadFramesAsync(5);
        await AdvanceWhilePlayingAsync(connection, timeProvider, 5);
        await AsyncTestHelpers.WaitUntilAsync(() => server.ReceivedRequests.Count(request => request.StartsWith("OPTIONS ")) == 2);
    }

    [Theory]
    [InlineData(0, 2)]
    [InlineData(5, 2)]
    [InlineData(10, 4)]
    [InlineData(15, 6)]
    public async Task WhenCameraDoesNotAnswerKeepAlive_ThenNextOneIsNotLater(int timeoutSeconds, int intervalSeconds)
    {
        // Arrange
        var timeProvider = new FakeTimeProvider();
        await using var server = new TestRtspServer
        {
            SessionTimeoutSeconds = timeoutSeconds,
            AnswerInstead = method => method == "OPTIONS" ? [] : null
        };
        await using var connection = await server.OpenAsync(timeProvider: timeProvider);

        for (var count = 1; count <= 3; count++)
        {
            // Act
            await AdvanceWhilePlayingAsync(connection, timeProvider, intervalSeconds);

            // Assert
            await AsyncTestHelpers.WaitUntilAsync(() => server.ReceivedRequests.Count(request => request.StartsWith("OPTIONS ")) == count);
        }
    }

    [Fact]
    public async Task WhenConnectionIsDisposed_ThenSocketClosesAndReaderEnds()
    {
        // Arrange
        await using var server = new TestRtspServer();
        var connection = await server.OpenAsync();
        await connection.ReadFramesAsync(1);
        var reading = connection.ReadToFailureAsync();

        // Act
        await connection.DisposeAsync();

        // Assert
        await reading;
        await AsyncTestHelpers.WaitUntilAsync(() => server.OpenConnectionCount == 0);
        Assert.Equal(1, server.ConnectionCount);
    }

    [Fact]
    public async Task WhenConnectionIsDisposed_ThenNoMoreKeepAliveIsPlanned()
    {
        // Arrange
        var timeProvider = new TimerRecordingTimeProvider();
        await using var server = new TestRtspServer();
        var connection = await server.OpenAsync(timeProvider: timeProvider);

        // Act
        await connection.DisposeAsync();
        var count = timeProvider.TimerCount;
        timeProvider.Advance(TimeSpan.FromMinutes(1));

        // Assert
        await Assert.ThrowsAsync<TimeoutException>(() => AsyncTestHelpers.WaitUntilAsync(() => timeProvider.TimerCount > count, TimeSpan.FromMilliseconds(500)));
    }

    [Fact]
    public async Task WhenOpeningIsCanceled_ThenSocketCloses()
    {
        // Arrange
        await using var server = new TestRtspServer { AnswerInstead = _ => [] };
        using var cancellation = new CancellationTokenSource();
        var opening = server.OpenAsync(cancellationToken: cancellation.Token);
        await AsyncTestHelpers.WaitUntilAsync(() => server.ReceivedRequests.Count == 1);

        // Act
        await cancellation.CancelAsync();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => opening);
        await AsyncTestHelpers.WaitUntilAsync(() => server.OpenConnectionCount == 0);
    }

    private static TestRtspServer CreateServer(params string[] challenges) =>
        new() { Path = PrivatePath, Username = Username, Password = Password, Challenges = challenges };

    /// <summary>The pictures of the fixture from its first one on, without parameter sets and other units.</summary>
    private static void AssertPictures(List<H264Frame> frames)
    {
        var expected = H264Fixture.LoadPictures("ball-high.h264").Take(frames.Count)
            .Select(picture => picture.Where(unit => (unit[0] & 0x1F) is 1 or 5));
        Assert.NotEmpty(frames);
        Assert.Equal(expected, frames.Select(frame => frame.Slices.Select(slice => slice.ToArray())));
        Assert.True(frames[0].IsKeyFrame);
    }

    /// <summary>Advances in steps that are shorter than the limit without packets, with new pictures in between.</summary>
    private static async Task AdvanceWhilePlayingAsync(RtspConnection connection, FakeTimeProvider timeProvider, int seconds)
    {
        for (var elapsed = 0; elapsed < seconds; elapsed++)
        {
            timeProvider.Advance(TimeSpan.FromSeconds(1));

            // Until one had to be waited for, because older pictures are in the queue when the test was held up.
            bool isNew;
            do
            {
                var reading = connection.ReadFramesAsync(1);
                isNew = !reading.IsCompleted;
                await reading;
            }
            while (!isNew);
        }
    }
}
