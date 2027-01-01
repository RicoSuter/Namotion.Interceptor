using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Namotion.Devices.RtspCameras.Tests;

public class RtspCameraServiceCollectionExtensionsTests
{
    [Fact]
    public async Task WhenAddRtspCamera_ThenItIsConfiguredAndHosted()
    {
        // Arrange
        var services = new ServiceCollection().AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));

        // Act
        services.AddRtspCamera(camera => camera.StreamUrl = "rtsp://192.168.1.123:554/stream1");
        await using var provider = services.BuildServiceProvider();

        // Assert
        var camera = provider.GetRequiredService<RtspCamera>();
        Assert.Equal("rtsp://192.168.1.123:554/stream1", camera.StreamUrl);
        Assert.NotEmpty(provider.GetServices<IHostedService>());
    }
}
