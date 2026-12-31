using System.Net.Sockets;
using Namotion.Devices.Matter.ThreadNetwork;
using Namotion.Matter.Testing;

namespace Namotion.Devices.Matter.Tests.ThreadNetwork;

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

    [Fact]
    public async Task WhenTheSecureConnectionFails_ThenTheMessageNamesTlsAndNotAnUnreachableBorderRouter()
    {
        // Arrange: the fake answers plain HTTP, so the TLS handshake of an https URL fails
        await using var router = await FakeThreadBorderRouter.StartAsync();
        var url = new UriBuilder(router.Url) { Scheme = Uri.UriSchemeHttps }.Uri;
        using var connection = new ThreadBorderRouterConnection(url, TimeProvider.System);

        // Act
        var exception = await Assert.ThrowsAsync<ThreadBorderRouterException>(() =>
            connection.SendAsync(HttpMethod.Get, "node/state", "application/json", json: null, onlyIfAbsent: false, CancellationToken.None));

        // Assert
        Assert.StartsWith("The secure connection (TLS) to the Thread border router failed", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("cannot be reached", exception.Message, StringComparison.Ordinal);
    }
}
