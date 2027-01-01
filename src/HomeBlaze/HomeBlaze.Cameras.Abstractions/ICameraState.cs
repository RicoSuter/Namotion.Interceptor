using System.ComponentModel;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Common;

namespace HomeBlaze.Cameras.Abstractions;

/// <summary>
/// State interface for cameras.
/// </summary>
[SubjectAbstraction]
[Description("Reports the latest captured image from a camera.")]
public interface ICameraState
{
    /// <summary>
    /// The last image that was captured, which can be old. <see cref="Image.CapturedAt"/> says how old. An image of
    /// <see cref="ICameraController.CaptureImageAsync"/> becomes the latest one before that call returns.
    /// </summary>
    [State(Position = 270, IsHistorized = false)]
    Image? LatestImage { get; }
}
