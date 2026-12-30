using System.Text;
using Namotion.Devices.RtspCameras.Tests.Testing;
using Namotion.Interceptor.Testing;

namespace Namotion.Devices.RtspCameras.Tests.Rtsp;

public class RtspConnectionLimitTests
{
    private const string UnreadableProblem = "sent data that cannot be read.";

    [Fact]
    public async Task When256KilobytesArriveWithoutMessage_ThenConnectionEnds()
    {
        // Arrange
        const int readAlong = 16 * 1024; // What arrives together with the message before does not count
        await using var server = new TestRtspServer { PlayInstead = [new byte[256 * 1024 + readAlong]] };

        // Act
        var failure = await server.GetFailureAsync();

        // Assert
        Assert.Equal(server.GetMessage(UnreadableProblem), failure.Message);
    }

    [Theory]
    [InlineData("RTSP/1.0 401 Unauthorized")]
    [InlineData("OPTIONS * RTSP/1.0")]
    public async Task WhenCameraSendsManyMessagesThatNobodyAskedFor_ThenConnectionEnds(string firstLine)
    {
        // Arrange
        var message = Encoding.ASCII.GetBytes($"{firstLine}\r\nCSeq: 99\r\n\r\n");
        await using var server = new TestRtspServer { PlayInstead = Enumerable.Repeat(message, 10_000) };

        // Act
        var failure = await server.GetFailureAsync();

        // Assert
        Assert.Equal(server.GetMessage(UnreadableProblem), failure.Message);
    }

    [Theory]
    [InlineData("WWW-Authenticate")]
    [InlineData("proxy-authenticate")]
    public async Task WhenMessageThatNobodyAskedForHasLongChallenge_ThenConnectionEnds(string header)
    {
        // Arrange
        var headers = string.Concat(Enumerable.Repeat($"{header}:a\n", 4000));
        await using var server = new TestRtspServer
        {
            PlayInstead = [Encoding.ASCII.GetBytes($"OPTIONS * RTSP/1.0\r\nCSeq: 99\r\n{headers}\r\n")]
        };

        // Act
        var failure = await server.GetFailureAsync();

        // Assert
        Assert.Equal(server.GetMessage(UnreadableProblem), failure.Message);
    }

    [Theory]
    [InlineData("OPTIONS * HTTP/1.0")]
    [InlineData("x")]
    public async Task WhenSomethingUnknownWithManyHeadersComesBetweenPackets_ThenConnectionEnds(string firstLine)
    {
        // Arrange
        var headers = string.Concat(Enumerable.Repeat("WWW-Authenticate:a\n", 2000));
        var unknown = Encoding.ASCII.GetBytes($"{firstLine}\r\nCSeq: 99\r\n{headers}\r\n");
        var packet = TestRtspServer.CreateInterleaved(new byte[1000], channel: 1);
        await using var server = new TestRtspServer { PlayInstead = Enumerable.Repeat<byte[]>([.. unknown, .. packet], 5) };

        // Act
        var failure = await server.GetFailureAsync();

        // Assert
        Assert.Equal(server.GetMessage(UnreadableProblem), failure.Message);
    }

    [Fact]
    public async Task WhenAnswerBeforeVideoIsLongerThan32Kilobytes_ThenConnectionEnds()
    {
        // Arrange
        var headers = string.Concat(Enumerable.Repeat("WWW-Authenticate:a\n", 4000));
        await using var server = new TestRtspServer
        {
            AnswerInstead = _ => [Encoding.ASCII.GetBytes($"RTSP/1.0 401 Unauthorized\r\nCSeq: 1\r\n{headers}\r\n")]
        };

        // Act
        var failure = await server.GetFailureAsync();

        // Assert
        Assert.Equal(server.GetMessage(UnreadableProblem), failure.Message);
    }

    [Theory]
    [InlineData(4000, "refused the login.")]
    [InlineData(5000, UnreadableProblem)]
    public async Task WhenChallengeIsLongerThan4Kilobytes_ThenItIsNotParsed(int length, string problem)
    {
        // Arrange
        await using var server = new TestRtspServer
        {
            Username = "viewer",
            Password = "secret",
            Challenges = [(TestRtspServer.DigestChallenge + ", extra=\"").PadRight(length, 'x') + "\""]
        };

        // Act
        var failure = await server.GetFailureAsync(password: "wrong-password");

        // Assert
        Assert.Equal(server.GetMessage(problem), failure.Message);
    }

    [Theory]
    [InlineData("a=control:track1", "a=control:")]
    [InlineData("a=control:*", "a=control:rtsp://host/")]
    public async Task WhenDescriptionHasVeryLongAddress_ThenItIsNotSentBack(string line, string start)
    {
        // Arrange
        await using var server = new TestRtspServer
        {
            EditDescription = description => description.Replace(line, start + new string('a', 3000))
        };

        // Act
        var failure = await server.GetFailureAsync();

        // Assert
        Assert.Equal(server.GetMessage(UnreadableProblem), failure.Message);
        Assert.Equal(["DESCRIBE " + server.Url], server.ReceivedRequests);
    }

    [Fact]
    public async Task WhenSessionIsVeryLong_ThenItIsNotSentBack()
    {
        // Arrange
        var setup = $"RTSP/1.0 200 OK\r\nCSeq: 2\r\nSession: {new string('1', 3000)}\r\n\r\n";
        await using var server = new TestRtspServer { AnswerInstead = method => method == "SETUP" ? [Encoding.ASCII.GetBytes(setup)] : null };

        // Act
        var failure = await server.GetFailureAsync();

        // Assert
        Assert.Equal(server.GetMessage(UnreadableProblem), failure.Message);
        Assert.Equal(2, server.ReceivedRequests.Count);
    }

    [Fact]
    public async Task WhenPacketEndsBeforeItsExtension_ThenConnectionEnds()
    {
        // Arrange
        var packet = TestRtspServer.CreateInterleaved([0x90, 96, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]);
        await using var server = new TestRtspServer { PlayInstead = [packet] };

        // Act
        var failure = await server.GetFailureAsync();

        // Assert
        Assert.Equal(server.GetMessage(UnreadableProblem), failure.Message);
    }

    [Fact]
    public async Task WhenAggregatedUnitIsLargerThanItsPacket_ThenConnectionEnds()
    {
        // Arrange
        await using var server = new TestRtspServer { PlayInstead = [TestRtspServer.CreatePacket([24, 0x10, 0, 0x65, 0x88], 1)] };

        // Act
        var failure = await server.GetFailureAsync();

        // Assert
        Assert.Equal(server.GetMessage("sends video that cannot be used. The camera sent a damaged video packet."), failure.Message);
    }

    [Fact]
    public async Task WhenKeyFrameHas3000Packets_ThenItArrives()
    {
        // Arrange
        await using var server = new TestRtspServer
        {
            PlayInstead = [.. CreateFragments(size: 1300, count: 3000), CreateNextPicture(2)]
        };

        // Act
        await using var connection = await server.OpenAsync();
        var frame = Assert.Single(await connection.ReadFramesAsync(1));

        // Assert
        Assert.True(frame.IsKeyFrame);
        Assert.Equal(1 + 3000 * 1300, Assert.Single(frame.Slices).Length);
    }

    [Fact]
    public async Task WhenMoreThan64PicturesWait_ThenConnectionEnds()
    {
        // Arrange
        await using var server = new TestRtspServer { PlayInstead = Enumerable.Range(1, 66).Select(index => CreateNextPicture((uint)index)) };

        // Act
        await using var connection = await server.OpenAsync();
        await AsyncTestHelpers.WaitUntilAsync(() => server.OpenConnectionCount == 0);

        // Assert
        Assert.Equal(64, (await connection.ReadFramesAsync(64)).Count);
        await AssertTooFastAsync(server, connection.ReadToFailureAsync());
    }

    [Fact]
    public async Task WhenMoreThan16MegabytesWait_ThenConnectionEnds()
    {
        // Arrange
        const int count = 6;
        await using var server = new TestRtspServer
        {
            PlayInstead = Enumerable.Range(1, count).SelectMany(index => CreateFragments(size: 60000, count: 65, timestamp: (uint)index))
        };

        // Act
        await using var connection = await server.OpenAsync();
        await AsyncTestHelpers.WaitUntilAsync(() => server.OpenConnectionCount == 0);

        // Assert
        Assert.Equal(4, (await connection.ReadFramesAsync(4)).Count);
        await AssertTooFastAsync(server, connection.ReadToFailureAsync());
    }

    [Fact]
    public async Task WhenPicturesAreRead_ThenMoreThan16MegabytesArrive()
    {
        // Arrange
        await using var server = new TestRtspServer
        {
            PlayInstead = Enumerable.Range(1, 8).SelectMany(index => CreateFragments(size: 60000, count: 65, timestamp: (uint)index))
        };

        // Act
        await using var connection = await server.OpenAsync();
        var frames = await connection.ReadFramesAsync(7);

        // Assert
        Assert.Equal(7, frames.Count);
    }

    private static async Task AssertTooFastAsync(TestRtspServer server, Task<CameraException> reading)
    {
        var failure = await reading;
        Assert.Equal(server.GetMessage("sends its video faster than it can be processed."), failure.Message);
    }

    private static byte[] CreateNextPicture(uint timestamp) => TestRtspServer.CreatePacket([0x65, 0x81, 2], timestamp);

    /// <summary>The packets of one key frame of a single slice.</summary>
    private static IEnumerable<byte[]> CreateFragments(int size, int count, uint timestamp = 1)
    {
        for (var index = 0; index < count; index++)
        {
            var start = index == 0 ? 0x80 : 0;
            var end = index == count - 1 ? 0x40 : 0;
            yield return TestRtspServer.CreatePacket([28 | 0x60, (byte)(start | end | 5), 0x80, .. new byte[size - 1]], timestamp);
        }
    }
}
