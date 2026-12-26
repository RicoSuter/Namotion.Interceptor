using Namotion.Devices.Matter.Runtime;

namespace Namotion.Devices.Matter.Tests.Controller;

public class MatterServerUrlTests
{
    [Theory]
    [InlineData("unix:///data/Matter/Server/matter.sock", null)]
    [InlineData("ws://192.168.1.20:5580/ws", null)]
    [InlineData("wss://matter.example.com/ws", null)]
    [InlineData("unix:relative.sock", "Enter the socket as an absolute path: unix:///path/to/socket.")]
    [InlineData("unix://data/Matter/Server/matter.sock", "Enter the socket as an absolute path: unix:///path/to/socket.")]
    [InlineData("unix:///", "Enter the socket as an absolute path: unix:///path/to/socket.")]
    [InlineData("unix:///C:/Users/runneradmin/AppData/Local/Temp/matter.sock", "Enter the socket as an absolute path: unix:///path/to/socket.")]
    [InlineData(@"unix://C:\Users\runneradmin\AppData\Local\Temp\matter.sock", "Enter the socket as an absolute path: unix:///path/to/socket.")]
    [InlineData("http://192.168.1.20:5580/ws", "Enter a unix://, ws:// or wss:// URL.")]
    [InlineData("not a url", "Enter a unix://, ws:// or wss:// URL.")]
    [InlineData(null, "Enter a unix://, ws:// or wss:// URL.")]
    public void WhenServerUrlIsChecked_ThenOnlyAnAbsoluteSocketOrAWebSocketIsAccepted(string? serverUrl, string? expectedError)
    {
        // Arrange: matterjs-server does not run on Windows, so there every socket URL is a configuration error
        if (OperatingSystem.IsWindows() && serverUrl?.StartsWith("unix:", StringComparison.Ordinal) == true)
        {
            expectedError = MatterServerUrl.WindowsSocketError;
        }

        // Act
        var error = MatterController.GetServerUrlError(serverUrl);

        // Assert
        Assert.Equal(expectedError, error);
    }

    [WindowsFact]
    public void WhenSocketUrlIsCheckedOnWindows_ThenTheErrorNamesTheWebSocketUrl()
    {
        // Act
        var error = MatterController.GetServerUrlError("unix:///data/Matter/Server/matter.sock");

        // Assert
        Assert.Equal(MatterServerUrl.WindowsSocketError, error);
    }
}
