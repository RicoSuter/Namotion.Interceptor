using System.ComponentModel;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.Cameras.Abstractions;
using HomeBlaze.Cameras.Abstractions.Video;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Namotion.Devices.RtspCameras.Rtsp;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry.Attributes;

namespace Namotion.Devices.RtspCameras;

/// <summary>A camera with an RTSP stream in H.264. It is connected only while an image is captured.</summary>
[Category("Cameras")]
[Description("Camera with an RTSP stream: images on demand")]
[DisplayName("RTSP camera")]
[SubjectIcon("Videocam")]
[InterceptorSubject]
public partial class RtspCamera : IHostedService, ICamera, IConfigurable, IMonitoredService, ITitleProvider, IIconProvider
{
    private const string DefaultName = "Camera";

    private static readonly ImageRequest FullSize = new();

    private readonly ILogger<RtspCamera> _logger;

    // Guards the fields below and every write of the state. The settings are taken over as a whole when the camera starts
    // or a configuration is applied, because the properties are written one by one before, and a capture in between must not
    // send the old login to the new address. The source is replaced with them, so whatever holds a canceled token is
    // outdated. It is null while the camera is not started, and the options also when there is no valid address.
    private readonly Lock _lock = new();
    private CancellationTokenSource? _stopping;
    private RtspConnectionOptions? _options;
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

        LatestImage = null;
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

    [State]
    public partial Image? LatestImage { get; internal set; }

    /// <summary>
    /// <see cref="ServiceStatus.Stopped"/> when the camera is not started or has no address, <see cref="ServiceStatus.Error"/>
    /// when the address is not valid, and <see cref="ServiceStatus.Unavailable"/> when the last capture failed. Otherwise
    /// <see cref="ServiceStatus.Running"/>, also without a connection.
    /// </summary>
    [State(IsDiscrete = true)]
    public partial ServiceStatus Status { get; internal set; }

    [State]
    public partial string? StatusMessage { get; internal set; }

    [Derived]
    public string Title => string.IsNullOrWhiteSpace(Name) ? DefaultName : Name;

    public string IconName => "Videocam";

    [Derived]
    [PropertyAttribute("CaptureImage", KnownAttributes.IsEnabled)]
    public bool CaptureImage_IsEnabled => !string.IsNullOrWhiteSpace(StreamUrl);

    internal TimeProvider TimeProvider { get; init; } = TimeProvider.System;

    /// <summary>
    /// Captures an image with the given settings, without a camera subject. Throws <see cref="CameraException"/> with a
    /// message for the user when the address is not valid or the camera provides no image.
    /// </summary>
    public static Task<Image> CaptureOnceAsync(
        string streamUrl, string? username, string? password, RtspAuthentication authentication, CancellationToken cancellationToken)
    {
        if (!StreamAddress.TryParse(streamUrl, out var url, out var error))
        {
            throw new CameraException(error);
        }

        var options = new RtspConnectionOptions(url, username, password, authentication);
        var image = new ImageCapture(options, TimeProvider.System, cancellationToken).CreateImageAsync(FullSize);
        ObserveFailure(image);
        return image.WaitAsync(cancellationToken);
    }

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

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            ReplaceSettings(isStarted: true);
        }

        return Task.CompletedTask;
    }

    /// <summary>Cancels a running capture, without waiting for it.</summary>
    public Task StopAsync(CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            ReplaceSettings(isStarted: false);
        }

        return Task.CompletedTask;
    }

    /// <summary>A running capture starts again with the new configuration, without waiting for the old one.</summary>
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
        _stopping = isStarted ? new CancellationTokenSource() : null;
        _capture = null;
        _options = null;
        if (!isStarted)
        {
            SetStatus(ServiceStatus.Stopped, null);
            return;
        }

        (_options, var status, var message) = ReadSettings();

        // Otherwise the image of another camera would stay. Stopping keeps it, because the address can be the same afterwards.
        if (_options?.Url != _latestImageUrl)
        {
            _latestImageUrl = _options?.Url;
            LatestImage = null;
        }

        SetStatus(status, message);
    }

    private (RtspConnectionOptions? Options, ServiceStatus Status, string? Message) ReadSettings()
    {
        if (string.IsNullOrWhiteSpace(StreamUrl))
        {
            return (null, ServiceStatus.Stopped, "No stream address is configured.");
        }

        var usesLowResolution = ImageResolution == VideoResolution.Low && !string.IsNullOrWhiteSpace(LowResolutionStreamUrl);
        var address = usesLowResolution ? LowResolutionStreamUrl : StreamUrl;
        return StreamAddress.TryParse(address, out var url, out var error)
            ? (new RtspConnectionOptions(url, Username, Password, Authentication), ServiceStatus.Running, null)
            : (null, ServiceStatus.Error, error);
    }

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
        Task<Image>? image;
        ImageCapture capture;
        lock (_lock)
        {
            if (_stopping is null || _options is null)
            {
                throw new InvalidOperationException(StatusMessage ?? "The camera is not running.");
            }

            // The work is shared, so it must not run in the context of one caller, such as its transaction.
            using var suppressedFlow = ExecutionContext.SuppressFlow();
            capture = _capture ??= new ImageCapture(_options, TimeProvider, _stopping.Token);
            if (!capture.Images.TryGetValue(request, out image))
            {
                image = Task.Run(() => CreateImageAsync(capture, request), CancellationToken.None);
                ObserveFailure(image);
                capture.Images.Add(request, image);
            }
        }

        // Both at once, so that nobody waits for a picture that is being decoded.
        using var leaving = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, capture.CancellationToken);
        try
        {
            return await image.WaitAsync(leaving.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException exception)
        {
            cancellationToken.ThrowIfCancellationRequested();
            lock (_lock)
            {
                if (_options is null)
                {
                    throw new CameraException("The capture was canceled, because the camera was changed, stopped or removed.", exception);
                }
            }
        }

        // The settings were changed, so nobody wants the old picture or its failure. This cannot loop, because each
        // repetition needs another change.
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

    /// <summary>Keeps a failure from being reported as unobserved when all callers have left.</summary>
    private static void ObserveFailure(Task task) => _ = task.ContinueWith(
        static failed => failed.Exception,
        CancellationToken.None,
        TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
        TaskScheduler.Default);

    /// <summary>
    /// Takes over the result of a capture and returns whether the status changed. Throws <see cref="OperationCanceledException"/>
    /// when the capture is outdated.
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

            var isChanged = StatusMessage != problem;
            SetStatus(problem is null ? ServiceStatus.Running : ServiceStatus.Unavailable, problem);
            return isChanged;
        }
    }
}
