using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.Matter.HomeBlaze.Controller;

namespace Namotion.Devices.Matter.HomeBlaze.Tests.Controller;

public class MatterConnectionStatusTests
{
    [Theory]
    [InlineData(true, "Ignored while connected", null)]
    [InlineData(false, null, null)]
    [InlineData(false, "", null)]
    [InlineData(false, "The connection to the Matter server was lost.", "The connection to the Matter server was lost.")]
    public void WhenTheConnectionStateIsRead_ThenOnlyADisconnectedControllerWithAMessageHasAReason(bool isConnected, string? statusMessage, string? expected)
    {
        // Arrange
        using var controller = new MatterController(NullLogger<MatterController>.Instance)
        {
            IsConnected = isConnected,
            StatusMessage = statusMessage
        };

        // Act
        var reason = MatterConnectionStatus.GetDisconnectedReason(controller);

        // Assert
        Assert.Equal(expected, reason);
    }
}
