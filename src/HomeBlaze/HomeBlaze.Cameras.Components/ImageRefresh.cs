using HomeBlaze.Abstractions.Common;
using HomeBlaze.Cameras.Abstractions;

namespace HomeBlaze.Cameras.Components;

/// <summary>
/// Decides for one viewer of one source when a new image is asked for. Viewers of a source that implements
/// <see cref="ICameraState"/> share its latest image, any other source is asked by each viewer. Not thread-safe.
/// </summary>
internal sealed class ImageRefresh(TimeProvider timeProvider)
{
    private static readonly TimeSpan MinimumWaitAfterFailure = TimeSpan.FromSeconds(60);

    // Without a maximum size, because only such an image becomes the latest one of a camera, which all viewers share.
    private static readonly ImageRequest FullSize = new();

    // The last image that this viewer asked for, of a source without ICameraState or of a camera that reported none after it.
    private Image? _ownImage;
    private long? _lastRequest;
    private bool _isRequesting;

    /// <summary>Why the last request failed, or null when there is a newer image or the last request did not fail.</summary>
    public string? Error { get; private set; }

    /// <summary>Gets the last image of the source, which can be old, without asking for a new one.</summary>
    public Image? GetCurrent(IImageProvider source) => (source as ICameraState)?.LatestImage ?? _ownImage;

    /// <summary>
    /// Gets how long <see cref="GetAsync"/> asks for no new image: while the current one is younger than the interval, and
    /// for the interval after a request of this viewer, or for 60 seconds after a failed one when that is longer.
    /// </summary>
    public TimeSpan GetTimeUntilDue(IImageProvider source, TimeSpan interval)
    {
        var wait = Error is not null && interval < MinimumWaitAfterFailure ? MinimumWaitAfterFailure : interval;
        if (_isRequesting)
        {
            return wait;
        }

        var afterRequest = _lastRequest is { } timestamp ? wait - timeProvider.GetElapsedTime(timestamp) : TimeSpan.Zero;
        var remaining = TimeSpan.FromTicks(Math.Max(afterRequest.Ticks, GetRemainingFreshness(source, interval).Ticks));
        return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
    }

    /// <summary>
    /// Gets the current image, after asking the source for a new one when that is due. A failed request does not throw but
    /// sets <see cref="Error"/>. Throws <see cref="OperationCanceledException"/> when the caller cancels.
    /// </summary>
    public async Task<Image?> GetAsync(IImageProvider source, TimeSpan interval, CancellationToken cancellationToken)
    {
        if (GetRemainingFreshness(source, interval) > TimeSpan.Zero)
        {
            // Also after a failure, when another viewer got this image.
            Error = null;
        }
        else if (GetTimeUntilDue(source, interval) == TimeSpan.Zero)
        {
            await RequestAsync(source, cancellationToken);
        }

        return GetCurrent(source);
    }

    // A time in the future comes from a wrong clock and says nothing about the age, so such an image is not fresh.
    private TimeSpan GetRemainingFreshness(IImageProvider source, TimeSpan interval)
    {
        var age = timeProvider.GetUtcNow() - GetCurrent(source)?.CapturedAt;
        return age is { } known && known >= TimeSpan.Zero ? interval - known : TimeSpan.Zero;
    }

    private async Task RequestAsync(IImageProvider source, CancellationToken cancellationToken)
    {
        _isRequesting = true;
        try
        {
            var image = await source.GetImageAsync(FullSize, cancellationToken);
            Error = null;

            // Not kept beside a latest image, so that nothing is shown after the camera dropped that one.
            _ownImage = source is ICameraState { LatestImage: not null } ? null : image ?? _ownImage;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            Error = exception.Message;
        }
        finally
        {
            _isRequesting = false;
            _lastRequest = timeProvider.GetTimestamp();
        }
    }
}
