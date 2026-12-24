using HomeBlaze.Energy.Blazor.Timelines.Stretches;

namespace HomeBlaze.Energy.Blazor.Timelines.Blocks;

/// <summary>
/// A stretch at its place in the lane of its charger.
/// </summary>
/// <param name="Stretch">The stretch.</param>
/// <param name="Top">The distance from the top of the axis in pixels.</param>
/// <param name="Height">The height in pixels.</param>
internal sealed record TimelineBlock(TimelineStretch Stretch, double Top, double Height)
{
    /// <summary>Whether a line of text fits into it.</summary>
    public bool HasRoomForText => Height >= TimelineBlockLayout.TextHeight - 0.001;
}
