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
        RunShared(() => ReadKeyFrameAsync(options, video, timeProvider, cancellationToken));

    private readonly Dictionary<ImageRequest, Task<Image>> _images = [];

    public CancellationToken CancellationToken => cancellationToken;

    /// <summary>
    /// Captures an image in full size with the given settings. Throws <see cref="CameraException"/> when the address is not
    /// valid or the camera provides no image.
    /// </summary>
    public static Task<Image> CaptureOnceAsync(
        string streamUrl, string? username, string? password, RtspAuthentication authentication, CancellationToken cancellationToken)
    {
        if (!RtspConnectionOptions.TryCreate(streamUrl, username, password, authentication, out var options, out var error))
        {
            throw new CameraException(error);
        }

        var image = new ImageCapture(options, null, TimeProvider.System, cancellationToken).CreateImageAsync(new ImageRequest());
        image.ObserveFailure();
        return image.WaitAsync(cancellationToken);
    }

    /// <summary>
    /// Returns the picture for the request, which <paramref name="createImageAsync"/> creates in the background for the first
    /// caller. Not thread-safe.
    /// </summary>
    public Task<Image> GetOrStartImage(ImageRequest request, Func<Task<Image>> createImageAsync)
    {
        if (!_images.TryGetValue(request, out var image))
        {
            image = RunShared(createImageAsync);
            image.ObserveFailure();
            _images.Add(request, image);
        }

        return image;
    }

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

    private static Task<T> RunShared<T>(Func<Task<T>> run)
    {
        // The work is shared, so it must not run in the context of one caller, such as its transaction.
        using var suppressedFlow = ExecutionContext.SuppressFlow();
        return Task.Run(run, CancellationToken.None);
    }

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
