using HomeBlaze.Abstractions.Common;
using ManagedCodecs;
using ManagedCodecs.Mjpeg;
using Namotion.Devices.RtspCameras.H264;
using Namotion.Devices.RtspCameras.Tests.Testing;
using Namotion.Interceptor.Testing;

namespace Namotion.Devices.RtspCameras.Tests.H264;

public class KeyFrameDecoderTests
{
    [Theory]
    [InlineData("ball-baseline.h264")]
    [InlineData("ball-high.h264")]
    public async Task WhenPictureIsDecoded_ThenBallIsWhereItWasDrawn(string fixture)
    {
        // Arrange
        var (format, keyFrame) = LoadKeyFrame(fixture);

        // Act
        var jpeg = await KeyFrameDecoder.DecodeToJpegAsync(format, keyFrame, new ImageRequest(), CancellationToken.None);

        // Assert
        using var picture = new MjpegDecoder().Decode(jpeg);
        Assert.Equal((640, 360), (picture.Width, picture.Height));

        // The ball is white, on black, in the middle of the first picture, with a radius of 19 pixels.
        Assert.All(new[] { (320, 180), (308, 180), (332, 180), (320, 168), (320, 192) },
            point => Assert.InRange(ReadLuma(picture, point), 220, 255));
        Assert.All(new[] { (290, 180), (350, 180), (320, 150), (320, 210), (20, 20), (620, 340) },
            point => Assert.InRange(ReadLuma(picture, point), 0, 35));
    }

    [Theory]
    [InlineData(320, null, 320, 180)]
    [InlineData(200, 50, 89, 50)]
    [InlineData(null, 90, 160, 90)]
    [InlineData(4000, 4000, 640, 360)]
    public async Task WhenMaximumSizeIsRequested_ThenPictureFitsAndIsNotEnlarged(int? maximumWidth, int? maximumHeight, int width, int height)
    {
        // Arrange
        var (format, keyFrame) = LoadKeyFrame("ball-high.h264");
        var request = new ImageRequest { MaximumWidth = maximumWidth, MaximumHeight = maximumHeight };

        // Act
        var jpeg = await KeyFrameDecoder.DecodeToJpegAsync(format, keyFrame, request, CancellationToken.None);

        // Assert
        using var picture = new MjpegDecoder().Decode(jpeg);
        Assert.InRange(picture.Width, width - 1, width + 1);
        Assert.InRange(picture.Height, height - 1, height);
    }

    [Fact]
    public async Task WhenFrameIsNoKeyFrame_ThenThrows()
    {
        // Arrange
        var (format, keyFrame) = LoadKeyFrame("ball-high.h264");

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentException>(() => KeyFrameDecoder.DecodeToJpegAsync(
            format, keyFrame with { IsKeyFrame = false }, new ImageRequest(), CancellationToken.None));
    }

    [Theory]
    [InlineData(new byte[] { 0x65 })]
    [InlineData(new byte[] { 0x65, 0xFF, 0xFF, 0xFF, 0xFF })]
    [InlineData(new byte[] { 0x65, 0x00, 0x00, 0x00, 0x00 })]
    public async Task WhenSlicesAreDamaged_ThenThrowsCameraException(byte[] slice)
    {
        // Arrange
        var (format, keyFrame) = LoadKeyFrame("ball-high.h264");
        var damaged = keyFrame with { Slices = [slice] };

        // Act & Assert
        var exception = await Assert.ThrowsAsync<CameraException>(() => KeyFrameDecoder.DecodeToJpegAsync(
            format, damaged, new ImageRequest(), CancellationToken.None));
        Assert.Equal("The picture of the camera cannot be read.", exception.Message);
    }

    [Theory]
    [InlineData(0x61)]
    [InlineData(0x65)]
    public async Task WhenKeyFrameHasSlicesThatNeedOtherPictures_ThenTheyAreNotDecoded(byte header)
    {
        // Arrange
        var (format, keyFrame) = LoadKeyFrame("ball-high.h264");
        var others = H264Fixture.LoadPictures("ball-high.h264")[1].Where(unit => (unit[0] & 0x1F) == 1);
        var mixed = keyFrame with { Slices = [.. keyFrame.Slices, .. others.Select(unit => new ReadOnlyMemory<byte>([header, .. unit[1..]]))] };

        // Act
        var expected = await KeyFrameDecoder.DecodeToJpegAsync(format, keyFrame, new ImageRequest(), CancellationToken.None);
        var jpeg = await KeyFrameDecoder.DecodeToJpegAsync(format, mixed, new ImageRequest(), CancellationToken.None);

        // Assert
        Assert.Equal(expected, jpeg);
    }

    [Fact]
    public async Task WhenAnotherDecodeRuns_ThenDecodeWaitsForIt()
    {
        // Arrange
        var (format, keyFrame) = LoadKeyFrame("ball-high.h264");
        await KeyFrameDecoder.DecodeToJpegAsync(format, keyFrame, new ImageRequest(), CancellationToken.None);
        await KeyFrameDecoder.Gate.WaitAsync();
        Task<byte[]> decode;
        try
        {
            // Act
            decode = KeyFrameDecoder.DecodeToJpegAsync(format, keyFrame, new ImageRequest(), CancellationToken.None);

            // Assert
            await Assert.ThrowsAsync<TimeoutException>(() => decode.WaitAsync(TimeSpan.FromMilliseconds(500)));
        }
        finally
        {
            KeyFrameDecoder.Gate.Release();
        }

        Assert.NotEmpty(await decode.WaitAsync(TestTimeouts.Default));
    }

    [Fact]
    public async Task WhenWaitForDecoderIsCanceled_ThenDecoderStaysUsable()
    {
        // Arrange
        var (format, keyFrame) = LoadKeyFrame("ball-high.h264");
        using var cancellation = new CancellationTokenSource();
        await KeyFrameDecoder.Gate.WaitAsync();
        try
        {
            var waiting = KeyFrameDecoder.DecodeToJpegAsync(format, keyFrame, new ImageRequest(), cancellation.Token);

            // Act
            await cancellation.CancelAsync();

            // Assert
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting.WaitAsync(TestTimeouts.Default));
        }
        finally
        {
            KeyFrameDecoder.Gate.Release();
        }

        var jpeg = await KeyFrameDecoder.DecodeToJpegAsync(format, keyFrame, new ImageRequest(), CancellationToken.None)
            .WaitAsync(TestTimeouts.Default);
        Assert.NotEmpty(jpeg);
    }

    private static int ReadLuma(VideoFrame picture, (int X, int Y) point) =>
        picture.Planes[0][picture.Offsets[0] + point.Y * picture.Strides[0] + point.X];

    private static (H264Format Format, H264Frame KeyFrame) LoadKeyFrame(string fixture)
    {
        var units = H264Fixture.LoadPictures(fixture)[0];
        var format = H264Format.Parse(
            units.Single(unit => (unit[0] & 0x1F) == 7),
            units.Single(unit => (unit[0] & 0x1F) == 8));
        ReadOnlyMemory<byte>[] slices = [.. units.Where(unit => (unit[0] & 0x1F) == 5)];
        return (format, new H264Frame(slices, 0, IsKeyFrame: true));
    }
}
