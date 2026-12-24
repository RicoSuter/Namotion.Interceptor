using HomeBlaze.Energy.Blazor.Timelines.Stretches;

namespace HomeBlaze.Energy.Blazor.Timelines.Blocks;

/// <summary>
/// Finds what the details of a block have to name, so that every pause can be reached, also one whose block is missing or too thin for a finger.
/// </summary>
internal static class BlockParts
{
    /// <param name="blocks">The blocks of the charger in this column, in their order.</param>
    /// <param name="selected">The stretch of the selected block.</param>
    /// <param name="parts">The stretches of the same charger and column, as fine as <see cref="StretchDetail.Parts"/>.</param>
    /// <returns>The parts from the start of the block until the next one with room for a text. The first one with room also has what was before it.</returns>
    public static IReadOnlyList<TimelineStretch> Get(IReadOnlyList<TimelineBlock> blocks, TimelineStretch selected, IEnumerable<TimelineStretch> parts)
    {
        var large = blocks.Where(block => block.HasRoomForText).Select(block => block.Stretch.From).ToArray();
        var from = large.Any(start => start < selected.From) ? selected.From : DateTimeOffset.MinValue;
        var to = large.Where(start => start > selected.From).DefaultIfEmpty(DateTimeOffset.MaxValue).First();
        return [.. parts.Where(part => part.From >= from && part.From < to && !IsMoment(part))];
    }

    // A car does not start to charge in the moment in which it is plugged in, so this is no waiting.
    private static bool IsMoment(TimelineStretch part) =>
        part is { Kind: StretchKind.Waiting, Session: { } session }
        && part.Source.GetCharging(session).StartedAt == part.To
        && part.To - part.From < StretchDetail.Parts.MaximumPause;
}
