using System.ComponentModel;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.Abstractions.Sensors;

namespace HomeBlaze.Cameras.Abstractions;

/// <summary>
/// Combined interface for cameras.
/// Composes ICameraState (readable), ICameraController (commandable) and IImageProvider.
/// </summary>
[SubjectAbstraction]
[Description("Combined camera with state and capture operations.")]
public interface ICamera : ICameraState, ICameraController, IImageProvider
{
    /// <summary>
    /// Captures an image. The requested size is not applied.
    /// </summary>
    Task<Image?> IImageProvider.GetImageAsync(ImageRequest request, CancellationToken cancellationToken) =>
        CaptureImageAsync(cancellationToken);
}
