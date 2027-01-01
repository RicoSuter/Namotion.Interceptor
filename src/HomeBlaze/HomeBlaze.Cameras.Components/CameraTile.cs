using System.ComponentModel;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.Cameras.Abstractions.Video;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Cameras.Components;

/// <summary>
/// A tile that shows the last picture of a camera and gets a new one from time to time while it is visible, or its live video.
/// </summary>
[Category("Dashboard")]
[Description("A tile that shows the last picture of a camera and refreshes it while it is visible, or its live video")]
[DisplayName("Camera tile")]
[SubjectIcon("Videocam")]
[InterceptorSubject]
public partial class CameraTile : IConfigurable, ITitleProvider
{
    /// <summary>The shortest <see cref="Interval"/>.</summary>
    public static readonly TimeSpan MinimumInterval = TimeSpan.FromSeconds(1);

    /// <summary>The <see cref="Interval"/> of a new tile, and of a view without an interval of its own.</summary>
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromSeconds(15);

    public CameraTile()
    {
        Mode = CameraTileMode.Snapshot;
        Interval = DefaultInterval;
        Fit = ImageFit.Crop;
    }

    /// <summary>
    /// Path of the camera, or of any other subject that implements <see cref="IImageProvider"/>.
    /// </summary>
    [Configuration]
    [SubjectPath(typeof(IImageProvider))]
    public partial string? Path { get; set; }

    /// <summary>
    /// The label of the tile. Defaults to the title of the subject.
    /// </summary>
    [Configuration]
    public partial string? Label { get; set; }

    /// <summary>
    /// Whether the tile shows pictures or live video, for which the subject must implement <see cref="IVideoStreamProvider"/>.
    /// </summary>
    [Configuration]
    public partial CameraTileMode Mode { get; set; }

    /// <summary>
    /// The age at which the picture is replaced by a new one. At least <see cref="MinimumInterval"/>.
    /// Live video uses it only in a browser that cannot play the video.
    /// </summary>
    [Configuration]
    public partial TimeSpan Interval { get; set; }

    /// <summary>
    /// How the picture fills a tile of another shape.
    /// </summary>
    [Configuration]
    public partial ImageFit Fit { get; set; }

    public string? Title => null;

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
