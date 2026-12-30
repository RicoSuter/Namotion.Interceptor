using HomeBlaze.Abstractions.Common;
using Namotion.Devices.RtspCameras.H264;
using Namotion.Devices.RtspCameras.Rtsp;

namespace Namotion.Devices.RtspCameras;

/// <summary>One key frame of a camera, shared by all pictures that are made from it.</summary>
internal sealed class ImageCapture(RtspConnectionOptions options, TimeProvider timeProvider, CancellationToken cancellationToken)
{
    private static readonly TimeSpan CaptureTimeout = TimeSpan.FromSeconds(15);

    private readonly Task<(H264Format Format, H264Frame Frame, DateTimeOffset CapturedAt)> _keyFrame =
        Task.Run(() => ReadKeyFrameAsync(options, timeProvider, cancellationToken), cancellationToken);

    public CancellationToken CancellationToken => cancellationToken;

    /// <summary>The pictures that were asked for so far. Not thread-safe.</summary>
    public Dictionary<ImageRequest, Task<Image>> Images { get; } = [];

    /// <summary>
    /// Makes a picture in the requested size. Throws <see cref="CameraException"/> when there is none. The cancellation does
    /// not stop a picture that is being decoded, so a caller that must not wait for it leaves on its own.
    /// </summary>
    public async Task<Image> CreateImageAsync(ImageRequest request)
    {
        var (format, frame, capturedAt) = await _keyFrame.ConfigureAwait(false);
        var jpeg = await KeyFrameDecoder.DecodeToJpegAsync(format, frame, request, cancellationToken).ConfigureAwait(false);
        return new Image { Data = jpeg, ContentType = "image/jpeg", CapturedAt = capturedAt };
    }

    private static async Task<(H264Format, H264Frame, DateTimeOffset)> ReadKeyFrameAsync(
        RtspConnectionOptions options, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        using var timeout = new CancellationTokenSource(CaptureTimeout, timeProvider);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        try
        {
            var connection = await RtspConnection.OpenAsync(options, timeProvider, cancellation.Token).ConfigureAwait(false);
            await using (connection.ConfigureAwait(false))
            {
                var frame = await connection.ReadFramesAsync(cancellation.Token).FirstAsync(cancellation.Token).ConfigureAwait(false);
                return (connection.Format!, frame, timeProvider.GetUtcNow());
            }
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw options.CreateException($"sent no complete picture within {CaptureTimeout.TotalSeconds:0} seconds.", exception);
        }
    }
}
