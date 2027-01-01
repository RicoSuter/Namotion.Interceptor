using System.ComponentModel;
using HomeBlaze.Abstractions.Attributes;

namespace HomeBlaze.Cameras.Abstractions;

/// <summary>
/// State interface for cameras that report where they look.
/// </summary>
[SubjectAbstraction]
[Description("Reports the pan, tilt and zoom position of a camera.")]
public interface ICameraPositionState
{
    /// <summary>
    /// The horizontal position from -1 (left end) to 1 (right end), or null when it is not known or not reported.
    /// </summary>
    [State(Unit = StateUnit.Percent, Position = 271)]
    decimal? Pan { get; }

    /// <summary>
    /// The vertical position from -1 (lower end) to 1 (upper end), or null when it is not known or not reported.
    /// </summary>
    [State(Unit = StateUnit.Percent, Position = 272)]
    decimal? Tilt { get; }

    /// <summary>
    /// The zoom position from 0 (all the way out) to 1 (all the way in), or null when it is not known or not reported.
    /// </summary>
    [State(Unit = StateUnit.Percent, Position = 273)]
    decimal? Zoom { get; }
}
