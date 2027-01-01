using Namotion.Devices.RtspCameras.Rtsp;

namespace Namotion.Devices.RtspCameras.Tests;

public class StreamAddressTests
{
    private const string InvalidError = "Enter an address such as rtsp://192.168.1.123:554/stream1.";
    private const string LoginError = "Enter the username and password in their own fields, not in the address.";
    private const string NumberSignError = "Write %23 instead of # in the address.";

    [Theory]
    [InlineData("rtsp://192.168.1.123:554/stream1", "192.168.1.123:554")]
    [InlineData("  RTSP://192.168.1.123/stream1 ", "192.168.1.123:554")]
    [InlineData("rtsp://camera.local:8554", "camera.local:8554")]
    [InlineData("rtsp://[::1]:8554/live?channel=1&subtype=0", "[::1]:8554")]
    [InlineData("rtsp://192.168.1.123/user=viewer%40home", "192.168.1.123:554")]
    [InlineData("rtsp://192.168.1.123/live?password=a%23b", "192.168.1.123:554")]
    public void WhenAddressIsValid_ThenItIsAcceptedWithDefaultPort(string input, string hostAndPort)
    {
        // Act
        var isValid = StreamAddress.TryParse(input, out var url, out var error);

        // Assert
        Assert.True(isValid);
        Assert.Null(error);
        Assert.Equal(new Uri(input), url);
        Assert.Equal(hostAndPort, new RtspConnectionOptions(url!, null, null, RtspAuthentication.Digest).ToString());
    }

    [Theory]
    [InlineData(null, InvalidError)]
    [InlineData("", InvalidError)]
    [InlineData("  ", InvalidError)]
    [InlineData("192.168.1.123", InvalidError)]
    [InlineData("/stream1", InvalidError)]
    [InlineData("http://192.168.1.123/stream1", InvalidError)]
    [InlineData("rtsps://192.168.1.123/stream1", InvalidError)]
    [InlineData("rtsp://", InvalidError)]
    [InlineData("rtsp:///stream1", InvalidError)]
    [InlineData("rtsp:192.168.1.123/stream1", InvalidError)]
    [InlineData("rtsp://192.168.1.123:99999/stream1", InvalidError)]
    [InlineData("rtsp://viewer:secret@192.168.1.123/stream1", LoginError)]
    [InlineData("rtsp://viewer@192.168.1.123/stream1", LoginError)]
    [InlineData("rtsp://:secret@192.168.1.123/stream1", LoginError)]
    [InlineData("rtsp://viewer:12/3@192.168.1.123/stream1", LoginError)]
    [InlineData("rtsp://viewer:sec/ret@192.168.1.123/stream1", LoginError)]
    [InlineData("rtsp://viewer:sec#ret@192.168.1.123/stream1", LoginError)]
    [InlineData("rtsp://192.168.1.123/live?password=a#b", NumberSignError)]
    [InlineData("rtsp://192.168.1.123/stream1#", NumberSignError)]
    [InlineData("rtsp://192.168.1.123#1", NumberSignError)]
    public void WhenAddressIsInvalid_ThenErrorSaysWhatToEnter(string? input, string expectedError)
    {
        // Act
        var isValid = StreamAddress.TryParse(input, out var url, out var error);

        // Assert
        Assert.False(isValid);
        Assert.Null(url);
        Assert.Equal(expectedError, error);
    }
}
