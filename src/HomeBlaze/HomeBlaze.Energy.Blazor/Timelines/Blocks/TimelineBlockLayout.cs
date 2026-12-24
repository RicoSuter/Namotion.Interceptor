using HomeBlaze.Energy.Blazor.Timelines.Stretches;

namespace HomeBlaze.Energy.Blazor.Timelines.Blocks;

/// <summary>Places the stretches of a charger below each other. Every charging begins at its time, and what is too short for it ends later.</summary>
internal static class TimelineBlockLayout
{
    /// <summary>The height in pixels that a line of text needs.</summary>
    public const double TextHeight = 24;

    // Less cannot be seen as an outline.
    private const double MinimumOutlineHeight = 4;

    /// <param name="stretches">The stretches of one charger in one column, in their order and as fine as <see cref="StretchDetail.Timeline"/>.</param>
    /// <param name="axis">The axis.</param>
    /// <returns>
    /// The blocks from top to bottom. A short charging has room for its text unless another one begins before that, also below the end of the axis. A
    /// wait or a full car gets what is left, and is left out without any room, unless the charger would have no block at all.
    /// </returns>
    public static IEnumerable<TimelineBlock> Create(IReadOnlyList<TimelineStretch> stretches, TimelineAxis axis)
    {
        var previousEnd = 0d;
        for (var index = 0; index < stretches.Count; index++)
        {
            var stretch = stretches[index];
            var isCharging = stretch.Kind == StretchKind.Charging;
            var top = axis.GetTop(stretch.From);
            var bottom = Math.Min(axis.Height, axis.GetTop(stretch.To));
            if (isCharging)
            {
                var next = stretches.Skip(index + 1).FirstOrDefault(other => other.Kind == StretchKind.Charging);
                bottom = Math.Min(Math.Max(bottom, top + TextHeight), next is null ? double.MaxValue : axis.GetTop(next.From));
            }
            else
            {
                top = Math.Max(previousEnd, top);
                bottom = previousEnd == 0d && index == stretches.Count - 1 ? Math.Max(bottom, top + MinimumOutlineHeight) : bottom;
            }

            if (isCharging || bottom - top >= MinimumOutlineHeight)
            {
                previousEnd = bottom;
                yield return new TimelineBlock(stretch, top, bottom - top);
            }
        }
    }
}
