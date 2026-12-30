using HomeBlaze.Abstractions.Common;
using Namotion.Devices.RtspCameras.H264;
using Namotion.Devices.RtspCameras.Rtsp;
using Namotion.Devices.RtspCameras.Streaming;

namespace Namotion.Devices.RtspCameras;

/// <summary>
/// One key frame of a camera, shared by all pictures that are made from it. It comes from the live video if that is open
/// and has one soon, otherwise from a connection of its own.
/// </summary>
internal sealed class ImageCapture(
    RtspConnectionOptions options, SharedStream? video, TimeProvider timeProvider, CancellationToken cancellationToken)
{
    // Some cameras send a key frame only at the start of a connection and then rarely, so a new connection is faster.
    private static readonly TimeSpan VideoTimeout = TimeSpan.FromSeconds(5);

    private readonly Task<(H264Format Format, H264Frame Frame, DateTimeOffset CapturedAt)> _keyFrame =
        Task.Run(() => ReadKeyFrameAsync(options, video, timeProvider, cancellationToken), cancellationToken);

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

    /// <summary>Keeps a failure from being reported as unobserved when all callers have left.</summary>
    public static void ObserveFailure(Task task) => _ = task.ContinueWith(
        static failed => failed.Exception,
        CancellationToken.None,
        TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
        TaskScheduler.Default);

    private static async Task<(H264Format, H264Frame, DateTimeOffset)> ReadKeyFrameAsync(
        RtspConnectionOptions options, SharedStream? video, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        using var timeout = new CancellationTokenSource(RtspConnectionOptions.PictureTimeout, timeProvider);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        try
        {
            if (await ReadKeyFrameOfVideoAsync(video, timeProvider, cancellation.Token).ConfigureAwait(false) is var (format, keyFrame))
            {
                return (format, keyFrame, timeProvider.GetUtcNow());
            }

            var connection = await RtspConnection.OpenAsync(options, timeProvider, cancellation.Token).ConfigureAwait(false);
            await using (connection.ConfigureAwait(false))
            {
                var frame = await connection.ReadFramesAsync(cancellation.Token).FirstAsync(cancellation.Token).ConfigureAwait(false);
                return (connection.Format!, frame, timeProvider.GetUtcNow());
            }
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw options.CreatePictureTimeoutException(exception);
        }
    }

    /// <summary>Returns null when the video is not open, ends before its next key frame or has none for too long.</summary>
    private static async Task<(H264Format, H264Frame)?> ReadKeyFrameOfVideoAsync(
        SharedStream? video, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        if (video is null)
        {
            return null;
        }

        try
        {
            return await video.GetNextKeyFrameAsync().WaitAsync(VideoTimeout, timeProvider, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            return null;
        }
    }
}
