using System.Net.Sockets;
using Namotion.Devices.Philips.Hue.Tests.Testing;
using Xunit;

namespace Namotion.Devices.Philips.Hue.Tests;

public class HueEventStreamTests
{
    [Fact]
    public async Task WhenConnected_ThenTheSocketUsesTcpKeepAlive()
    {
        // Arrange
        await using var fakeBridge = await FakeHueBridge.StartAsync();
        using var handler = HueEventStream.CreateHandler();
        var connect = handler.ConnectCallback!;
        Socket? socket = null;
        handler.ConnectCallback = async (context, cancellationToken) =>
        {
            var stream = await connect(context, cancellationToken);
            socket = ((NetworkStream)stream).Socket;
            return stream;
        };
        using var httpClient = new HttpClient(handler);

        // Act
        using var response = await httpClient.GetAsync(
            $"https://{fakeBridge.HostAddress}/api/config", HttpCompletionOption.ResponseHeadersRead);

        // Assert
        Assert.True(response.IsSuccessStatusCode);
        Assert.NotNull(socket);
        Assert.NotEqual(0, socket.GetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive));
        Assert.Equal(30, socket.GetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime));
        Assert.Equal(10, socket.GetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval));
        Assert.Equal(3, socket.GetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount));
    }
}
