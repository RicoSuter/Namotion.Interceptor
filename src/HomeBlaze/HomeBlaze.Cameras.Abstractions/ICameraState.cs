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
    /// The last image that was captured, which can be old. <see cref="Image.CapturedAt"/> says how old.
    /// </summary>
    [State(Position = 270, IsHistorized = false)]
    Image? LatestImage { get; }
}
