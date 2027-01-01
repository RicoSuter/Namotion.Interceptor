using Namotion.Devices.RtspCameras.Rtsp;

namespace Namotion.Devices.RtspCameras.Tests.Rtsp;

public class LimitedStreamTests
{
    // Not with a real connection, because .NET cannot reset one on macOS.
    [Fact]
    public async Task WhenConnectionIsReset_ThenStreamHasEnded()
    {
        // Arrange
        await using var stream = new LimitedStream(new ResetStream(), () => { });

        // Act
        await Assert.ThrowsAsync<IOException>(async () => await stream.ReadExactlyAsync(new byte[1]));

        // Assert
        Assert.True(stream.HasEnded);
    }

    private sealed class ResetStream : MemoryStream
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            ValueTask.FromException<int>(new IOException("The connection was reset."));
    }
}
