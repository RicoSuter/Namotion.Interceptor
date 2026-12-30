using System.ComponentModel;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.Abstractions.Sensors;
using HomeBlaze.Cameras.Abstractions;
using HomeBlaze.Cameras.Abstractions.Video;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Namotion.Devices.RtspCameras.Onvif;
using Namotion.Devices.RtspCameras.Rtsp;
using Namotion.Devices.RtspCameras.Streaming;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry.Attributes;

namespace Namotion.Devices.RtspCameras;

/// <summary>
/// A camera with an RTSP stream in H.264, which can also be moved and report motion over ONVIF. The stream is opened only while
/// an image is captured or somebody watches it. With an <see cref="OnvifPort"/>, the camera is also asked for its position when it
/// starts or its configuration changes, and all the time for motion while <see cref="DetectMotion"/> is on.
/// </summary>
[Category("Cameras")]
[Description("Camera with an RTSP stream: live video, images on demand, movement and motion")]
[DisplayName("RTSP camera")]
[SubjectIcon("Videocam")]
[InterceptorSubject]
[System.Diagnostics.CodeAnalysis.SuppressMessage("SonarAnalyzer", "S1200", Justification = "A device root aggregates its function subjects and the capability interfaces it implements; splitting it would only spread the same dependencies across files.")]
public partial class RtspCamera : IHostedService, ICamera, ICameraMovementController, ICameraPositionState, ICameraPositionController, IPresenceSensor, IVideoStreamProvider, IConfigurable, IMonitoredService, ITitleProvider, IIconProvider
{
    private const string DefaultName = "Camera";

    private static readonly ImageRequest FullSize = new();

    private readonly ILogger<RtspCamera> _logger;

    // Guards the fields below and every write of the state. The settings are taken over as a whole when the camera starts
    // or a configuration is applied, because the properties are written one by one before, and a capture in between must not
    // send the old login to the new address. The source is replaced with them, so whatever holds a canceled token is
    // outdated. It is null while the camera is not started, and the streams also when an address is not valid. Both are the
    // same stream when there is only one address. A stream never holds its own lock when it calls the camera. Replacing them
    // does not wait, so for up to a second a connection can overlap with the one of the configuration before.
    private readonly Lock _lock = new();
    private CancellationTokenSource? _stopping;
    private CameraStream? _fullStream;
    private CameraStream? _lowStream;
    private CameraStream? _imageStream; // The one of both that images are taken from
    private ImageCapture? _capture;
    private Uri? _latestImageUrl;

    public RtspCamera(ILogger<RtspCamera> logger)
    {
        _logger = logger;

        Name = DefaultName;
        StreamUrl = null;
        LowResolutionStreamUrl = null;
        Username = null;
        Password = null;
        Authentication = RtspAuthentication.Digest;
        ImageResolution = VideoResolution.Full;
        StreamIdleTimeout = TimeSpan.FromSeconds(10);
        OnvifPort = null;
        DetectMotion = false;

        LatestImage = null;
        Pan = null;
        Tilt = null;
        Zoom = null;
        IsStreaming = false;
        IsPresent = null;
        MotionStatusMessage = null;
        Status = ServiceStatus.Stopped;
        StatusMessage = null;
    }

    [Configuration]
    public partial string Name { get; set; }

    /// <summary>The address of the stream in full resolution, see <see cref="StreamAddress"/>. Without one, the camera is stopped.</summary>
    [Configuration]
    public partial string? StreamUrl { get; set; }

    /// <summary>The address of the stream in low resolution, if the camera has one.</summary>
    [Configuration]
    public partial string? LowResolutionStreamUrl { get; set; }

    [Configuration]
    public partial string? Username { get; set; }

    [Configuration(IsSecret = true)]
    public partial string? Password { get; set; }

    [Configuration]
    public partial RtspAuthentication Authentication { get; set; }

    /// <summary>The stream that images are taken from. Without a <see cref="LowResolutionStreamUrl"/>, always the one in full resolution.</summary>
    [Configuration]
    public partial VideoResolution ImageResolution { get; set; }

    /// <summary>How long a connection for live video stays open after the last viewer left, so that the next one does not wait for a new one.</summary>
    [Configuration]
    public partial TimeSpan StreamIdleTimeout { get; set; }

    /// <summary>The port of ONVIF on the host of <see cref="StreamUrl"/>, or null when it is not known. Without it, the camera cannot be moved and reports neither its position nor motion.</summary>
    [Configuration]
    public partial int? OnvifPort { get; set; }

    /// <summary>Whether the camera is asked all the time whether it sees motion. Needs the <see cref="OnvifPort"/>.</summary>
    [Configuration]
    public partial bool DetectMotion { get; set; }

    [State]
    public partial Image? LatestImage { get; internal set; }

    /// <summary>
    /// The horizontal position from -1 to 1, right is positive, or null when it is not known. The position is read when the camera
    /// starts, when its movement capabilities are asked for and after it was moved, so not when something else moves it.
    /// </summary>
    [State]
    [Category("Movement")]
    public partial decimal? Pan { get; internal set; }

    /// <summary>The vertical position from -1 to 1, up is positive, or null when it is not known. Read together with <see cref="Pan"/>.</summary>
    [State]
    [Category("Movement")]
    public partial decimal? Tilt { get; internal set; }

    /// <summary>The zoom position from 0 to 1, or null when it is not known. Read together with <see cref="Pan"/>.</summary>
    [State]
    [Category("Movement")]
    public partial decimal? Zoom { get; internal set; }

    /// <summary>Whether a connection for live video is open. It stays open for the <see cref="StreamIdleTimeout"/> after the last viewer left.</summary>
    [State(IsDiscrete = true)]
    public partial bool IsStreaming { get; internal set; }

    /// <summary>Whether the camera reports motion, or null when it is not asked or does not answer.</summary>
    [State("Motion", IsDiscrete = true)]
    public partial bool? IsPresent { get; internal set; }

    /// <summary>Why the camera cannot report motion, or null. The <see cref="Status"/> does not include it.</summary>
    [State(Position = 221, IsHistorized = false)]
    public partial string? MotionStatusMessage { get; internal set; }

    /// <summary>
    /// <see cref="ServiceStatus.Stopped"/> when the camera is not started or has no address, <see cref="ServiceStatus.Error"/>
    /// when an address is not valid, and <see cref="ServiceStatus.Unavailable"/> while the last attempt to get an image or
    /// video from one of the addresses failed. Otherwise <see cref="ServiceStatus.Running"/>, also without a connection.
    /// </summary>
    [State(IsDiscrete = true)]
    public partial ServiceStatus Status { get; internal set; }

    [State]
    public partial string? StatusMessage { get; internal set; }

    [Derived]
    public string Title => string.IsNullOrWhiteSpace(Name) ? DefaultName : Name;

    public string IconName => "Videocam";

    /// <summary>
    /// Red while the <see cref="Status"/> is an error or unavailable, green while it is running and a video is open or an image
    /// was taken, and otherwise null, because the camera is stopped or was not asked for anything yet.
    /// </summary>
    [Derived]
    public string? IconColor => Status switch
    {
        ServiceStatus.Error or ServiceStatus.Unavailable => "Error",
        ServiceStatus.Running when IsStreaming || LatestImage is not null => "Success",
        _ => null
    };

    [Derived]
    [PropertyAttribute("CaptureImage", KnownAttributes.IsEnabled)]
    public bool CaptureImage_IsEnabled => !string.IsNullOrWhiteSpace(StreamUrl);

    [Derived]
    [PropertyAttribute("Move", KnownAttributes.IsEnabled)]
    public bool Move_IsEnabled => !string.IsNullOrWhiteSpace(StreamUrl) && OnvifPort is not null;

    [Derived]
    [PropertyAttribute("StopMovement", KnownAttributes.IsEnabled)]
    public bool StopMovement_IsEnabled => Move_IsEnabled;

    [Derived]
    [PropertyAttribute("MoveToPosition", KnownAttributes.IsEnabled)]
    public bool MoveToPosition_IsEnabled => Move_IsEnabled;

    internal TimeProvider TimeProvider { get; init; } = TimeProvider.System;

    /// <summary>
    /// Captures an image with the given settings, without a camera subject. Throws <see cref="CameraException"/> with a
    /// message for the user when the address is not valid or the camera provides no image.
    /// </summary>
    public static Task<Image> CaptureOnceAsync(
        string streamUrl, string? username, string? password, RtspAuthentication authentication, CancellationToken cancellationToken) =>
        ImageCapture.CaptureOnceAsync(streamUrl, username, password, authentication, cancellationToken);

    /// <summary>
    /// Takes a new image, which becomes the <see cref="LatestImage"/>. Calls that overlap share one image. Throws
    /// <see cref="CameraException"/> when the camera provides none, and <see cref="InvalidOperationException"/> when the camera
    /// is not started or has no valid address.
    /// </summary>
    [Operation(Title = "Capture image", Description = "Takes a new image from the camera.", Icon = "PhotoCamera", Position = 1)]
    public Task<Image?> CaptureImageAsync(CancellationToken cancellationToken) => CaptureAsync(FullSize, cancellationToken);

    /// <summary>Shows the camera in full screen to the person who runs the operation, until the view is closed.</summary>
    [Operation(Title = "View", Description = "Shows the camera in full screen.", Icon = "Fullscreen", RequiresUserInterface = true)]
    public Task ViewAsync([FromServices] ICameraViewer viewer, CancellationToken cancellationToken) =>
        viewer.ShowAsync(this, null, cancellationToken);

    Task<Image?> IImageProvider.GetImageAsync(ImageRequest request, CancellationToken cancellationToken) => CaptureAsync(request, cancellationToken);

    /// <summary>
    /// Opens the live video, which all viewers of an address share. Without a low resolution address, both resolutions are
    /// the same video. Throws <see cref="CameraException"/> when the camera sends none, and
    /// <see cref="InvalidOperationException"/> when the camera is not started or has no valid address.
    /// </summary>
    public Task<IVideoStream> OpenVideoStreamAsync(VideoStreamRequest request, CancellationToken cancellationToken) =>
        GetStream(request.Resolution).Video.OpenAsync(cancellationToken);

    /// <summary>
    /// Gets what the camera can move. Without an <see cref="OnvifPort"/>, it is nothing and has a
    /// <see cref="CameraMovementCapabilities.Hint"/>, also while the camera is not started. Otherwise the camera is asked once for a
    /// configuration, but again after an attempt that failed, and one minute after a refused login. Throws
    /// <see cref="CameraException"/> when it does not say it, and <see cref="InvalidOperationException"/> when the camera is
    /// not started, has no valid address or has several video sources and does not name the one of <see cref="StreamUrl"/>.
    /// Also starts to read the position, without waiting for it.
    /// </summary>
    public Task<CameraMovementCapabilities> GetMovementCapabilitiesAsync(CancellationToken cancellationToken) =>
        OnvifPort is null
            ? Task.FromResult(new CameraMovementCapabilities { Hint = "If this camera can be moved, enter its ONVIF port in its settings and open this view again." })
            : GetStream(VideoResolution.Full).Movement.GetCapabilitiesAsync(cancellationToken);

    /// <inheritdoc />
    [Category("Movement")]
    [Operation(Title = "Move", Description = "Pans, tilts and zooms the camera at speeds from -100 to 100 %. Positive is right, up and in, negative is left, down and out. Ends after 2 seconds unless it is repeated.", Icon = "ControlCamera", Position = 2)]
    public Task MoveAsync(
        [OperationParameter(Unit = StateUnit.Percent)] decimal pan,
        [OperationParameter(Unit = StateUnit.Percent)] decimal tilt,
        [OperationParameter(Unit = StateUnit.Percent)] decimal zoom,
        CancellationToken cancellationToken) =>
        GetStream(VideoResolution.Full).Movement.MoveAsync(pan, tilt, zoom, cancellationToken);

    /// <inheritdoc />
    [Category("Movement")]
    [Operation(Title = "Stop", Description = "Stops panning, tilting and zooming.", Icon = "Stop", Position = 3)]
    public Task StopMovementAsync(CancellationToken cancellationToken) =>
        GetStream(VideoResolution.Full).Movement.StopAsync(cancellationToken);

    /// <inheritdoc />
    [Category("Movement")]
    [Operation(Title = "Move to position", Description = "Moves the camera to a position. Pan and tilt are from -100 to 100 %, passed as -1 to 1, and right and up are positive. Zoom is from 0 to 100 %, passed as 0 to 1. What is left out stays as it is, but pan and tilt are only moved together.", Icon = "MyLocation", Position = 4)]
    public Task MoveToPositionAsync(
        [OperationParameter(Unit = StateUnit.Percent)] decimal? pan,
        [OperationParameter(Unit = StateUnit.Percent)] decimal? tilt,
        [OperationParameter(Unit = StateUnit.Percent)] decimal? zoom,
        CancellationToken cancellationToken) =>
        GetStream(VideoResolution.Full).Movement.MoveToPositionAsync(pan, tilt, zoom, cancellationToken);

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            ReplaceSettings(isStarted: true);
        }

        return Task.CompletedTask;
    }

    /// <summary>Ends a running capture, the live video and the reading of the position and of motion, without waiting for them.</summary>
    public Task StopAsync(CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            ReplaceSettings(isStarted: false);
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Ends the live video and starts a running capture and the reading of the position and of motion again with the new
    /// configuration, without waiting for the old ones.
    /// </summary>
    public Task ApplyConfigurationAsync(CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            if (_stopping is not null)
            {
                ReplaceSettings(isStarted: true);
            }
        }

        return Task.CompletedTask;
    }

    // Called inside the lock.
    private void ReplaceSettings(bool isStarted)
    {
        // Marks the token as canceled at once, but runs what is registered on it in the background.
        _ = _stopping?.CancelAsync();
        var stopping = isStarted ? new CancellationTokenSource() : null;
        _stopping = stopping;
        _capture = null;
        _fullStream = _lowStream = _imageStream = null;

        // The state is written after the fields, so that the camera stays usable when a subscriber throws.
        if (stopping is null)
        {
            SetStatus(ServiceStatus.Stopped, null);
            ResetActivities();
            return;
        }

        var (status, message) = CreateStreams(stopping.Token);
        _imageStream = ImageResolution == VideoResolution.Low ? _lowStream : _fullStream;

        // Otherwise the image of another camera would stay. Stopping keeps it, because the address can be the same afterwards.
        if (_imageStream?.Options.Url != _latestImageUrl)
        {
            _latestImageUrl = _imageStream?.Options.Url;
            LatestImage = null;

            // The write above can have stopped the camera or replaced its settings again.
            if (_stopping != stopping)
            {
                return;
            }
        }

        SetStatus(status, message);
        ResetActivities();
    }

    // Called inside the lock.
    private void ResetActivities()
    {
        Pan = null;
        Tilt = null;
        Zoom = null;
        IsStreaming = false;
        IsPresent = null;
        MotionStatusMessage = null;
    }

    // Called inside the lock.
    private (ServiceStatus Status, string? Message) CreateStreams(CancellationToken stopping)
    {
        if (string.IsNullOrWhiteSpace(StreamUrl))
        {
            return (ServiceStatus.Stopped, "No stream address is configured.");
        }

        var lowResolutionUrl = string.IsNullOrWhiteSpace(LowResolutionStreamUrl) ? StreamUrl : LowResolutionStreamUrl;
        if (!RtspConnectionOptions.TryCreate(StreamUrl, Username, Password, Authentication, out var full, out var error) ||
            !RtspConnectionOptions.TryCreate(lowResolutionUrl, Username, Password, Authentication, out var low, out error))
        {
            return (ServiceStatus.Error, error);
        }

        _fullStream = CreateStream(full, stopping);
        _lowStream = low == full ? _fullStream : CreateStream(low, stopping);
        _fullStream.StartPositionReader(_logger, OnPositionChanged);
        if (DetectMotion)
        {
            _fullStream.StartMotionReader(_logger, OnMotionChanged);
        }

        return (ServiceStatus.Running, null);
    }

    private CameraStream CreateStream(RtspConnectionOptions options, CancellationToken stopping) =>
        new(options, OnvifPort, StreamIdleTimeout, TimeProvider, OnVideoChanged, stopping);

    /// <summary>Throws <see cref="InvalidOperationException"/> when the camera is not started or has no valid address.</summary>
    private CameraStream GetStream(VideoResolution resolution)
    {
        lock (_lock)
        {
            return (resolution == VideoResolution.Low ? _lowStream : _fullStream) ?? throw CreateNotRunningException();
        }
    }

    private void OnVideoChanged(CameraStream stream, bool isStreaming, CameraException? failure)
    {
        var isNewProblem = false;
        UpdateState(
            stream,
            () =>
            {
                stream.IsStreaming = isStreaming;
                IsStreaming = _fullStream!.IsStreaming || _lowStream!.IsStreaming;
            },
            // Closing the video when nobody watches is no attempt.
            () => isNewProblem = (isStreaming || failure is not null) && SetProblem(stream, failure?.Message));
        if (failure is not null && isNewProblem)
        {
            _logger.LogWarning(failure, "{Message}", failure.Message);
        }
    }

    private void OnPositionChanged(CameraStream stream, OnvifPosition position) =>
        UpdateState(stream, () => Pan = position.Pan, () => Tilt = position.Tilt, () => Zoom = position.Zoom);

    private void OnMotionChanged(CameraStream stream, bool? isMotion, string? problem) =>
        UpdateState(stream, () => IsPresent = isMotion, () => MotionStatusMessage = problem);

    /// <summary>
    /// Writes the state one after the other, as long as the stream belongs to the applied configuration, because each write can
    /// stop the camera. Does not throw.
    /// </summary>
    private void UpdateState(CameraStream stream, params ReadOnlySpan<Action> writes)
    {
        try
        {
            lock (_lock)
            {
                foreach (var write in writes)
                {
                    if (IsCurrent(stream))
                    {
                        write();
                    }
                }
            }
        }
        catch (Exception exception)
        {
            // Somebody who is told about the state failed, which must not end the video of the others or the reading.
            _logger.LogError(exception, "The state of the camera could not be updated.");
        }
    }

    /// <summary>Whether the stream belongs to the applied configuration.</summary>
    // Called inside the lock.
    private bool IsCurrent(CameraStream stream) => stream == _fullStream || stream == _lowStream;

    /// <summary>Takes over the result of the last attempt with an address and returns whether it is another one than before.</summary>
    // Called inside the lock.
    private bool SetProblem(CameraStream stream, string? problem)
    {
        var isChanged = stream.Problem != problem;
        stream.Problem = problem;
        var message = _fullStream!.Problem ?? _lowStream!.Problem;
        SetStatus(message is null ? ServiceStatus.Running : ServiceStatus.Unavailable, message);
        return isChanged;
    }

    private InvalidOperationException CreateNotRunningException() => new(StatusMessage ?? "The camera is not running.");

    // Called inside the lock.
    private void SetStatus(ServiceStatus status, string? message)
    {
        Status = status;

        // A listener of the status can have stopped the camera, which then has no message.
        if (Status == status)
        {
            StatusMessage = message;
        }
    }

    private async Task<Image?> CaptureAsync(ImageRequest request, CancellationToken cancellationToken)
    {
        Task<Image> image;
        ImageCapture capture;
        lock (_lock)
        {
            if (_stopping is null || _imageStream is null)
            {
                throw CreateNotRunningException();
            }

            capture = _capture ??= new ImageCapture(_imageStream.Options, _imageStream.Video, TimeProvider, _stopping.Token);
            image = capture.GetOrStartImage(request, () => CreateImageAsync(capture, request));
        }

        // Both at once, so that nobody waits for a picture that is being decoded.
        using var leaving = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, capture.CancellationToken);
        try
        {
            return await image.WaitAsync(leaving.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested || capture.CancellationToken.IsCancellationRequested)
        {
            cancellationToken.ThrowIfCancellationRequested();
        }

        // The settings were changed or the camera was stopped, so nobody wants the old picture or its failure. This cannot
        // loop, because each repetition needs another change.
        return await CaptureAsync(request, cancellationToken).ConfigureAwait(false);
    }

    private async Task<Image> CreateImageAsync(ImageCapture capture, ImageRequest request)
    {
        try
        {
            var image = await capture.CreateImageAsync(request).ConfigureAwait(false);
            Finish(capture, request == FullSize ? image : null, null);
            return image;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            if (Finish(capture, null, exception.Message))
            {
                _logger.LogWarning(exception, "{Message}", exception.Message);
            }

            throw;
        }
    }

    /// <summary>
    /// Takes over the result of a capture and returns whether the problem of its address changed. Throws
    /// <see cref="OperationCanceledException"/> when the capture is outdated.
    /// </summary>
    private bool Finish(ImageCapture capture, Image? image, string? problem)
    {
        lock (_lock)
        {
            capture.CancellationToken.ThrowIfCancellationRequested();

            // Later callers get a new image, also when another size of this one is still being made. Before the first write of
            // the state, because a listener can throw.
            var isFirst = _capture == capture;
            if (isFirst)
            {
                _capture = null;
            }

            LatestImage = image ?? LatestImage;

            // Only the first picture of a capture decides about the status. A newer capture may already have done so when
            // another size of this one is finished. The write above can have stopped the camera or replaced its settings.
            if (!isFirst || capture.CancellationToken.IsCancellationRequested)
            {
                return false;
            }

            return SetProblem(_imageStream!, problem);
        }
    }
}
