using System.ComponentModel;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Common;

namespace HomeBlaze.Cameras.Abstractions;

/// <summary>
/// Controller interface for cameras.
/// </summary>
[SubjectAbstraction]
[Description("Controls a camera with image capture operations.")]
public interface ICameraController
{
    /// <summary>
    /// Captures a new image from the camera. It becomes the <see cref="ICameraState.LatestImage"/> before the call returns.
    /// </summary>
    /// <returns>The image, or null when there is no picture right now. A placeholder is never returned.</returns>
    /// <exception cref="InvalidOperationException">
    /// Another attempt is of no use before something changes, for example because the camera is not running. Any other
    /// exception is a failed attempt with a message for the user.
    /// </exception>
    [Operation]
    Task<Image?> CaptureImageAsync(CancellationToken cancellationToken);
}
