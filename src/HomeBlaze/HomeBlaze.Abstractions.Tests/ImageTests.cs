using System.Text.Json;
using HomeBlaze.Abstractions.Common;

namespace HomeBlaze.Abstractions.Tests;

public class ImageTests
{
    private static readonly byte[] Data = [1, 2, 3];

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void WhenMaximumWidthIsZero_ThenThrows(int size)
    {
        // Act & Assert
        Assert.Throws<ArgumentOutOfRangeException>(() => new ImageRequest { MaximumWidth = size });
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void WhenMaximumHeightIsZero_ThenThrows(int size)
    {
        // Act & Assert
        Assert.Throws<ArgumentOutOfRangeException>(() => new ImageRequest { MaximumHeight = size });
    }

    [Fact]
    public void WhenMaximumSizeIsOneOrNotSet_ThenItIsKept()
    {
        // Act
        var request = new ImageRequest { MaximumWidth = 1, MaximumHeight = null };

        // Assert
        Assert.Equal(1, request.MaximumWidth);
        Assert.Null(request.MaximumHeight);
    }

    [Fact]
    public void WhenImageIsSerialized_ThenOnlyTypeAndSizeAreWritten()
    {
        // Arrange
        var image = new Image
        {
            Data = Data,
            ContentType = "image/jpeg",
            CapturedAt = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero)
        };

        // Act
        var json = JsonSerializer.Serialize<object>(image);

        // Assert
        Assert.Equal("""{"contentType":"image/jpeg","size":3,"capturedAt":"2026-01-02T03:04:05+00:00"}""", json);
        Assert.DoesNotContain(Convert.ToBase64String(Data), json);
    }

    [Fact]
    public void WhenImageWithoutCaptureTimeIsSerialized_ThenCaptureTimeIsLeftOut()
    {
        // Arrange
        var image = new Image { Data = Data, ContentType = "image/jpeg" };

        // Act
        var json = JsonSerializer.Serialize(image);

        // Assert
        Assert.Equal("""{"contentType":"image/jpeg","size":3}""", json);
    }

    [Fact]
    public void WhenImageIsDeserialized_ThenThrowsNotSupported()
    {
        // Act & Assert
        Assert.Throws<NotSupportedException>(() => JsonSerializer.Deserialize<Image>("""{"contentType":"image/jpeg","size":3}"""));
    }
}
