using HomeBlaze.Abstractions.Common;
using HomeBlaze.Abstractions.Sensors;

namespace HomeBlaze.Cameras.Abstractions.Tests;

public class CameraAbstractionTests
{
    [Fact]
    public async Task WhenCameraIsAskedForImage_ThenItCaptures()
    {
        // Arrange
        var image = new Image { Data = new byte[] { 1 }, ContentType = "image/jpeg" };
        IImageProvider provider = new TestCamera(image);

        // Act
        var result = await provider.GetImageAsync(new ImageRequest { MaximumWidth = 320 }, CancellationToken.None);

        // Assert
        Assert.Same(image, result);
    }

    private sealed class TestCamera(Image image) : ICamera
    {
        public Image? LatestImage => null;

        public Task<Image?> CaptureImageAsync(CancellationToken cancellationToken) => Task.FromResult<Image?>(image);
    }
}
