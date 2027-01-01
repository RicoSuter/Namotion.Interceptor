using Bunit;
using HomeBlaze.Components.Tests.Access;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.ZWave;
using Namotion.Devices.ZWave.HomeBlaze;
using Namotion.ZWave;

namespace HomeBlaze.Host.Tests.Access;

/// <summary>The widget of a Z-Wave device shows no last known status as the current one, whatever the viewer may read.</summary>
public sealed class ZWaveDeviceWidgetAccessTests : WidgetAccessTestBase
{
    [Theory]
    [InlineData(true, "Alive")]
    [InlineData(false, "Disconnected")]
    public void WhenThePingStateIsNotReadable_ThenTheConnectionDecidesAboutTheStatus(bool isStickConnected, string expectedStatus)
    {
        // Arrange
        var device = CreateDevice(isStickConnected);
        Permissions.CannotRead.Add(Member(device, nameof(ZWaveDevice.Ping_IsEnabled)));

        // Act
        var rendered = Render<ZWaveDeviceWidget>(parameters => parameters.Add(widget => widget.Subject, device));

        // Assert
        Assert.Equal(expectedStatus, rendered.Find(".mud-chip").TextContent.Trim());
    }

    private static ZWaveDevice CreateDevice(bool isStickConnected)
    {
        var hub = Attach(new ZWaveHub(NullLogger<ZWaveHub>.Instance, NullLoggerFactory.Instance));
        hub.Devices = new Dictionary<int, ZWaveDevice> { [20] = new(hub, 20) { Status = ZWaveNodeStatus.Alive } };
        hub.IsConnected = isStickConnected;
        return hub.Devices[20];
    }
}
