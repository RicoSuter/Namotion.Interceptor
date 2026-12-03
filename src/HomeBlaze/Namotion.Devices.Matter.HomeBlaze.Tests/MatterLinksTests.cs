namespace Namotion.Devices.Matter.HomeBlaze.Tests;

public class MatterLinksTests
{
    [Theory]
    [InlineData("ws://192.168.1.20:5580/ws", "http://192.168.1.20:5580/?url=ws%3A%2F%2F192.168.1.20%3A5580%2Fws")]
    [InlineData("ws://localhost:5581/ws", "http://localhost:5581/?url=ws%3A%2F%2Flocalhost%3A5581%2Fws")]
    [InlineData("ws://[fd00::1]:5580/ws", "http://[fd00::1]:5580/?url=ws%3A%2F%2F%5Bfd00%3A%3A1%5D%3A5580%2Fws")]
    [InlineData("ws://matter.local/ws", "http://matter.local/?url=ws%3A%2F%2Fmatter.local%2Fws")]
    public void WhenServerUrlIsAWebSocket_ThenDashboardIsHttpOnTheSameHostAndPortWithTheServerUrl(string serverUrl, string expectedUrl)
    {
        // Act
        var url = MatterLinks.GetDashboardUrl(serverUrl);

        // Assert
        Assert.Equal(expectedUrl, url);
    }

    [Theory]
    [InlineData("unix:///data/Matter/Server/matter.sock")]
    [InlineData("wss://matter.example.com/ws")]
    [InlineData("not a url")]
    [InlineData(null)]
    public void WhenServerUrlIsNoPlainWebSocket_ThenThereIsNoDashboard(string? serverUrl)
    {
        // Act
        var url = MatterLinks.GetDashboardUrl(serverUrl);

        // Assert
        Assert.Null(url);
    }

    [Theory]
    [InlineData("unix:///data/Matter/Server/matter.sock", null)]
    [InlineData("ws://192.168.1.20:5580/ws", null)]
    [InlineData("wss://matter.example.com/ws", null)]
    [InlineData("unix:relative.sock", "Enter the socket as an absolute path: unix:///path/to/socket.")]
    [InlineData("unix://data/Matter/Server/matter.sock", "Enter the socket as an absolute path: unix:///path/to/socket.")]
    [InlineData("http://192.168.1.20:5580/ws", "Enter a unix://, ws:// or wss:// URL.")]
    [InlineData("not a url", "Enter a unix://, ws:// or wss:// URL.")]
    [InlineData(null, "Enter a unix://, ws:// or wss:// URL.")]
    public void WhenServerUrlIsChecked_ThenOnlyAnAbsoluteSocketOrAWebSocketIsAccepted(string? serverUrl, string? expectedError)
    {
        // Act
        var error = MatterLinks.GetServerUrlError(serverUrl);

        // Assert
        Assert.Equal(expectedError, error);
    }
}
