using System.Runtime.CompilerServices;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.Cameras.Abstractions;

namespace HomeBlaze.Cameras.Components.Images;

/// <summary>
/// Decides for one viewer of one source when a new image is asked for. Viewers of a source that implements
/// <see cref="ICameraState"/> share its latest image, any other source is asked by each viewer. After a failure all
/// viewers of a source wait together. An instance is not thread-safe.
/// </summary>
internal sealed class ImageRefresh(TimeProvider timeProvider)
{
    private static readonly TimeSpan MinimumWaitAfterFailure = TimeSpan.FromSeconds(60);

    // Without a maximum size, because only such an image becomes the latest one of a camera, which all viewers share.
    private static readonly ImageRequest FullSize = new();

    // Shared by the viewers of a source, because some cameras lock out a login that fails too often.
    private static readonly ConditionalWeakTable<IImageProvider, Failure> Failures = [];

    // The last image that this viewer asked for, of a source without ICameraState or of a camera that reported none after it.
    private Image? _ownImage;
    private long? _lastRequest;
    private bool _hadImageAfterLastRequest;
    private bool _isRequesting;

    /// <summary>
    /// Gets why the last request of any viewer of the source failed, or null when it did not fail or the source has got a
    /// newer image or another status since.
    /// </summary>
    public static string? GetError(IImageProvider source) => GetFailure(source)?.Error;

    /// <summary>Gets the last image of the source, which can be old, without asking for a new one.</summary>
    public Image? GetCurrent(IImageProvider source) => (source as ICameraState)?.LatestImage ?? _ownImage;

    /// <summary>
    /// Gets how long <see cref="GetAsync"/> asks for no new image: while the current one is younger than the interval, for
    /// the interval after a request of this viewer, and after a failed request of any viewer for 60 seconds or the interval,
    /// whichever is longer. A newer image or another status of the source ends the wait after a failure. A camera that
    /// dropped its image since the last request is asked at once.
    /// </summary>
    public TimeSpan GetTimeUntilDue(IImageProvider source, TimeSpan interval)
    {
        if (_isRequesting)
        {
            return interval;
        }

        var remaining = GetRemainingFreshness(source, interval);
        _hadImageAfterLastRequest |= GetCurrent(source) is not null;
        var hasDroppedImage = _hadImageAfterLastRequest && GetCurrent(source) is null;
        if (_lastRequest is { } timestamp && !hasDroppedImage)
        {
            remaining = Longer(remaining, interval - timeProvider.GetElapsedTime(timestamp));
        }

        if (GetFailure(source) is { } failure)
        {
            remaining = Longer(remaining, Longer(interval, MinimumWaitAfterFailure) - timeProvider.GetElapsedTime(failure.Timestamp));
        }

        return Longer(remaining, TimeSpan.Zero);
    }

    /// <summary>
    /// Gets the current image, after asking the source for a new one when that is due. A failed request does not throw, see
    /// <see cref="GetError"/>. Throws <see cref="OperationCanceledException"/> when the caller cancels.
    /// </summary>
    public async Task<Image?> GetAsync(IImageProvider source, TimeSpan interval, CancellationToken cancellationToken)
    {
        if (GetTimeUntilDue(source, interval) == TimeSpan.Zero)
        {
            await RequestAsync(source, cancellationToken);
        }

        return GetCurrent(source);
    }

    private static TimeSpan Longer(TimeSpan first, TimeSpan second) => first > second ? first : second;

    private static Failure? GetFailure(IImageProvider source)
    {
        if (!Failures.TryGetValue(source, out var failure))
        {
            return null;
        }

        // Another status means that somebody corrected or restarted the source.
        if (failure.Status != GetStatus(source) ||
            (source is ICameraState { LatestImage: { } latest } && !failure.IsImageBefore(latest)))
        {
            Failures.Remove(source);
            return null;
        }

        return failure;
    }

    private static ServiceStatus? GetStatus(IImageProvider source) => (source as IMonitoredService)?.Status;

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
            Failures.Remove(source);
            _lastRequest = timeProvider.GetTimestamp();

            // Not kept beside a latest image, so that nothing is shown after the camera dropped that one.
            _ownImage = source is ICameraState { LatestImage: not null } ? null : image ?? _ownImage;
            _hadImageAfterLastRequest = GetCurrent(source) is not null;
        }
        catch (Exception exception)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // The status after the failure, because the failure itself can change it.
            Failures.AddOrUpdate(source, new Failure(
                exception.Message, timeProvider.GetTimestamp(), GetStatus(source), (source as ICameraState)?.LatestImage));
        }
        finally
        {
            _isRequesting = false;
        }
    }

    private sealed class Failure(string error, long timestamp, ServiceStatus? status, Image? imageBefore)
    {
        // Weak, so that the failure does not keep the bytes of an image that the camera replaced.
        private readonly WeakReference<Image?> _imageBefore = new(imageBefore);

        public string Error { get; } = error;

        public long Timestamp { get; } = timestamp;

        /// <summary>The status of the source right after the failure, or null when it has none.</summary>
        public ServiceStatus? Status { get; } = status;

        /// <summary>Whether the image was already the latest one of the camera when the request failed.</summary>
        public bool IsImageBefore(Image image) => _imageBefore.TryGetTarget(out var before) && ReferenceEquals(before, image);
    }
}
