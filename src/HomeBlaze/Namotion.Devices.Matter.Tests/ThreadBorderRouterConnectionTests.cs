using System.Net.Sockets;

namespace Namotion.Devices.Matter.Tests;

public class ThreadBorderRouterConnectionTests
{
    [Fact]
    public void WhenTheSocketIsMissing_ThenTheReasonNamesItsPath()
    {
        // Arrange: .NET reports a missing socket file as an address that is not available
        var exception = new HttpRequestException("failed", new SocketException((int)SocketError.AddressNotAvailable));

        // Act
        var reason = ThreadBorderRouterConnection.GetReason(exception, "/data/Matter/Thread/otbr.sock");

        // Assert
        Assert.Equal("the socket /data/Matter/Thread/otbr.sock does not exist", reason);
    }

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
