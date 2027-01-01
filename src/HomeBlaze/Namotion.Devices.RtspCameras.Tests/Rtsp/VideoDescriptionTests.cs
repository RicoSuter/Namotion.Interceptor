using System.Text;
using Namotion.Devices.RtspCameras.Rtsp;
using Rtsp.Messages;

namespace Namotion.Devices.RtspCameras.Tests.Rtsp;

public class VideoDescriptionTests
{
    private const string Url = "rtsp://camera/stream1?user=viewer";

    [Theory]
    [InlineData(null, "*", "track1", Url, Url + "/track1")]
    [InlineData("rtsp://camera/live/", "*", "track1", "rtsp://camera/live/", "rtsp://camera/live/track1")]
    [InlineData("rtsp://camera/live/", "*", "rtsp://camera/video", "rtsp://camera/live/", "rtsp://camera/video")]
    [InlineData("/live/", "*", "track1", Url, Url + "/track1")]
    [InlineData("rtsp://camera/live/", "rtsp://camera/all", "track1", "rtsp://camera/all", "rtsp://camera/all/track1")]
    [InlineData(null, "*", "", Url, Url)]
    public void WhenDescriptionHasAddresses_ThenThoseOfStreamAndTrackAreFound(
        string? contentBase, string sessionControl, string trackControl, string streamUrl, string trackUrl)
    {
        // Arrange
        var answer = CreateAnswer($"a=control:{sessionControl}\r\nm=video 0 RTP/AVP 96\r\na=control:{trackControl}\r\na=rtpmap:96 H264/90000\r\n");
        if (contentBase is not null)
        {
            answer.Headers["Content-Base"] = contentBase;
        }

        // Act
        var description = Read(answer);

        // Assert
        Assert.Equal((streamUrl, trackUrl), (description.StreamUrl, description.TrackUrl));
    }

    [Theory]
    [InlineData("a=rtpmap:96  H264/90000")]
    [InlineData("a=rtpmap:96   H264/90000")]
    public void WhenFormatNameFollowsSeveralSpaces_ThenItIsFound(string line)
    {
        // Act
        var description = Read(CreateAnswer($"m=video 0 RTP/AVP 96\r\n{line}\r\n"));

        // Assert
        Assert.Equal(96, description.PayloadType);
    }

    private static VideoDescription Read(RtspResponse answer) =>
        VideoDescription.Read(answer, Url, new RtspConnectionOptions(new Uri(Url), null, null, RtspAuthentication.Digest));

    private static RtspResponse CreateAnswer(string lines) =>
        new() { Data = Encoding.UTF8.GetBytes("v=0\r\no=- 1 1 IN IP4 127.0.0.1\r\ns=Test\r\nt=0 0\r\n" + lines) };
}
