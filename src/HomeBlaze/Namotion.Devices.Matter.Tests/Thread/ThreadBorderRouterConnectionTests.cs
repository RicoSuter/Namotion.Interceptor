using System.Net.Sockets;
using Namotion.Devices.Matter.Thread;

namespace Namotion.Devices.Matter.Tests.Thread;

public class ThreadBorderRouterConnectionTests
{
    [Fact]
    public void WhenTheSocketCannotBeOpened_ThenTheReasonIsTheSocketErrorAndNotAMissingSocket()
    {
        // Arrange: a folder without access hides whether the socket exists
        var socketException = new SocketException((int)SocketError.AccessDenied);
        var exception = new HttpRequestException("failed", socketException);

        // Act
        var reason = ThreadBorderRouterConnection.GetReason(exception, "/no-such-folder/otbr.sock");

        // Assert
        Assert.Equal(socketException.Message, reason);
    }
}
