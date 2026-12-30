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
    /// Captures a new image from the camera. A failed attempt throws.
    /// </summary>
    /// <returns>The image, or null when there is no picture right now. A placeholder is never returned.</returns>
    [Operation]
    Task<Image?> CaptureImageAsync(CancellationToken cancellationToken);
}
