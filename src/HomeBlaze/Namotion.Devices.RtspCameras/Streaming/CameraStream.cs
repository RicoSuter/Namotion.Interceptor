using Microsoft.Extensions.Logging;
using Namotion.Devices.RtspCameras.Onvif;
using Namotion.Devices.RtspCameras.Rtsp;

namespace Namotion.Devices.RtspCameras.Streaming;

/// <summary>One stream address of a camera, for one configuration. The camera guards the state with its lock.</summary>
internal sealed class CameraStream
{
    private readonly int? _onvifPort;
    private readonly TimeProvider _timeProvider;
    private readonly CancellationToken _stopping;

    /// <param name="options">The address and the login.</param>
    /// <param name="onvifPort">The port of ONVIF on the host of the address, or null.</param>
    /// <param name="idleTimeout">How long the connection for video stays open after the last viewer left.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="onVideoChanged">Called as described for <see cref="SharedStream"/>, with this stream.</param>
    /// <param name="stopping">Ends the video, the movement and the reading of the position and of motion.</param>
    public CameraStream(
        RtspConnectionOptions options, int? onvifPort, TimeSpan idleTimeout, TimeProvider timeProvider,
        Action<CameraStream, bool, CameraException?> onVideoChanged, CancellationToken stopping)
    {
        _onvifPort = onvifPort;
        _timeProvider = timeProvider;
        _stopping = stopping;
        Options = options;
        Video = new SharedStream(
            options,
            async cancellationToken => await RtspConnection.OpenAsync(options, timeProvider, cancellationToken).ConfigureAwait(false),
            idleTimeout,
            timeProvider,
            (isStreaming, failure) => onVideoChanged(this, isStreaming, failure),
            stopping);
        Movement = new OnvifMovement(options, onvifPort, timeProvider, stopping);
    }

    public RtspConnectionOptions Options { get; }

    public SharedStream Video { get; }

    /// <summary>Moves what the stream shows. Only the one of the stream in full resolution is used.</summary>
    public OnvifMovement Movement { get; }

    public bool IsStreaming { get; set; }

    /// <summary>Why the last attempt to get a picture or video failed, or null.</summary>
    public string? Problem { get; set; }

    /// <summary>Starts to read where the camera looks. Has to be called before the camera is moved.</summary>
    /// <param name="logger">Gets the problems.</param>
    /// <param name="onChanged">Called as described for <see cref="PositionReader"/>, with this stream and pan, tilt and zoom.</param>
    public void StartPositionReader(ILogger logger, Action<CameraStream, decimal?, decimal?, decimal?> onChanged) =>
        Movement.StartPositionReader(logger, position => onChanged(this, position.Pan, position.Tilt, position.Zoom));

    /// <summary>Starts to ask the camera for motion until it is stopped.</summary>
    /// <param name="logger">Gets the problems.</param>
    /// <param name="onChanged">Called as described for <see cref="MotionReader"/>, with this stream.</param>
    public void StartMotionReader(ILogger logger, Action<CameraStream, bool?, string?> onChanged)
    {
        var client = OnvifClient.Create(Options, _onvifPort, _timeProvider);
        new MotionReader(client, _timeProvider, logger, (isMotion, problem) => onChanged(this, isMotion, problem), _stopping).Start();
    }
}
