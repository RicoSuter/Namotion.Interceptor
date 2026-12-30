using Namotion.Devices.RtspCameras.Rtsp;

namespace Namotion.Devices.RtspCameras.Streaming;

/// <summary>One stream address of a camera, for one configuration. The camera guards the state with its lock.</summary>
internal sealed class CameraStream
{
    /// <param name="options">The address and the login.</param>
    /// <param name="idleTimeoutSeconds">For how many seconds the connection for video stays open after the last viewer left.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="onVideoChanged">Called as described for <see cref="SharedStream"/>, with this stream.</param>
    /// <param name="stopping">Ends the video.</param>
    public CameraStream(
        RtspConnectionOptions options, int idleTimeoutSeconds, TimeProvider timeProvider,
        Action<CameraStream, bool, CameraException?> onVideoChanged, CancellationToken stopping)
    {
        Options = options;
        Video = new SharedStream(
            options,
            async cancellationToken => await RtspConnection.OpenAsync(options, timeProvider, cancellationToken).ConfigureAwait(false),
            TimeSpan.FromSeconds(idleTimeoutSeconds),
            timeProvider,
            (isStreaming, failure) => onVideoChanged(this, isStreaming, failure),
            stopping);
    }

    public RtspConnectionOptions Options { get; }

    public SharedStream Video { get; }

    public bool IsStreaming { get; set; }

    /// <summary>Why the last attempt to get a picture or video failed, or null.</summary>
    public string? Problem { get; set; }
}
