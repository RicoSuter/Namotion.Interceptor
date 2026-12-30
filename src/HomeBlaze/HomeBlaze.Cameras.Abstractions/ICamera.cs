using System.ComponentModel;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.Abstractions.Sensors;

namespace HomeBlaze.Cameras.Abstractions;

/// <summary>
/// Combined interface for cameras.
/// Composes ICameraState (readable), ICameraController (commandable) and IImageProvider.
/// </summary>
/// <remarks>
/// <see cref="IImageProvider.GetImageAsync"/> captures with <see cref="ICameraController.CaptureImageAsync"/> and does not
/// apply the requested size, unless a camera implements it itself.
/// </remarks>
[SubjectAbstraction]
[Description("Combined camera with state and capture operations.")]
public interface ICamera : ICameraState, ICameraController, IImageProvider
{
    Task<Image?> IImageProvider.GetImageAsync(ImageRequest request, CancellationToken cancellationToken) =>
        CaptureImageAsync(cancellationToken);
}
