using Microsoft.Extensions.Time.Testing;
using Namotion.Devices.RtspCameras.Onvif;
using Namotion.Devices.RtspCameras.Tests.Testing;
using Namotion.Interceptor.Testing;

namespace Namotion.Devices.RtspCameras.Tests.Onvif;

public class RtspCameraSetupTests
{
    [Fact]
    public async Task WhenStreamsAreRead_ThenFullIsTheLargestAndLowTheSmallestInH264()
    {
        // Arrange
        await using var server = CreateServer(
            Profile("medium", "H264", 1280, 720),
            Profile("small", "H264", 640, 360),
            Profile("large", "H264", 2560, 1440),
            Profile("tiny", "JPEG", 320, 180),
            Profile("huge", "H265", 3840, 2160));

        // Act
        var streams = await ReadAsync(server);

        // Assert
        Assert.Equal(new RtspCameraStreams("rtsp://127.0.0.1:554/large", "rtsp://127.0.0.1:554/small"), streams);
    }

    [Theory]
    [InlineData("large", "source1")] // The same stream twice
    [InlineData("small", "source2")] // Shows something else
    public async Task WhenNoOtherStreamShowsTheSameVideo_ThenThereIsNoLowOne(string otherPath, string otherVideoSource)
    {
        // Arrange
        await using var server = CreateServer(
            Profile("large", "H264", 2560, 1440),
            Profile("other", "H264", 640, 360) with { StreamUrl = $"rtsp://127.0.0.2:554/{otherPath}", VideoSource = otherVideoSource });

        // Act
        var streams = await ReadAsync(server);

        // Assert
        Assert.Equal(new RtspCameraStreams("rtsp://127.0.0.1:554/large", null), streams);
    }

    [Theory]
    [InlineData("H265", "offers its video only in H.265. Only H.264 is supported: change the video format in the app of the camera.")]
    [InlineData("JPEG", "names no stream in H.264.")]
    [InlineData(null, "names no stream in H.264.")]
    public async Task WhenNoStreamIsInH264_ThenTheMessageSaysSo(string? codec, string problem)
    {
        // Arrange
        await using var server = CreateServer(Profile("main", codec, 2560, 1440));

        // Act
        var failure = await Assert.ThrowsAsync<CameraException>(() => ReadAsync(server));

        // Assert
        Assert.Equal($"The camera at 127.0.0.1:{server.Port} {problem}", failure.Message);
    }

    [Fact]
    public async Task WhenManySlowAnswersTakeTooLong_ThenReadingEndsAfter30Seconds()
    {
        // Arrange
        var timeProvider = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var server = new TestOnvifServer
        {
            Profiles = [.. Enumerable.Range(1, 10).Select(index => Profile($"stream{index}", "H264", 640, 360))],
            AnswerInstead = _ =>
            {
                timeProvider.Advance(TimeSpan.FromSeconds(8)); // Less than one answer may take
                return null;
            }
        };

        // Act
        var failure = await Assert.ThrowsAsync<CameraException>(() => ReadAsync(server, timeProvider));

        // Assert
        Assert.Equal($"The camera at 127.0.0.1:{server.Port} took longer than 30 seconds to answer.", failure.Message);
        Assert.Equal(["GetCapabilities", "GetProfiles", "GetStreamUri", "GetStreamUri"], server.ReceivedRequests.Select(request => request.Action));
    }

    private static TestOnvifServer CreateServer(params TestOnvifServer.Profile[] profiles) =>
        new() { Username = "viewer", Password = "correct-horse-battery", Profiles = profiles };

    private static TestOnvifServer.Profile Profile(string name, string? codec, int width, int height) =>
        new(name, codec, width, height, $"rtsp://127.0.0.2:554/{name}");

    private static Task<RtspCameraStreams> ReadAsync(TestOnvifServer server, TimeProvider? timeProvider = null) =>
        RtspCameraSetup.ReadStreamsAsync("127.0.0.1", server.Port, server.Username, server.Password, timeProvider ?? TimeProvider.System, CancellationToken.None)
            .WaitAsync(TestTimeouts.Default);
}
