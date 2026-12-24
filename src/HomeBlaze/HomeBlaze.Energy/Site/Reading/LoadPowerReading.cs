using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Site.Reading.Values;

namespace HomeBlaze.Energy.Site.Reading;

/// <summary>
/// The power of a load now.
/// </summary>
/// <param name="Power">The <see cref="LoadInput.Power"/> in W, null while no reading belongs to the last command.</param>
/// <param name="CountedPower">
/// The power in W that the load counts with in the surplus when it has <see cref="LoadInput.FollowsSurplus"/>: the measured one, and without it the least
/// that the last reading and the last command allow.
/// </param>
/// <param name="ReadAt">When <paramref name="Power"/> was read, null without it.</param>
/// <param name="SettlingUntil">The <see cref="LoadInput.SettlingUntil"/>.</param>
/// <param name="Missing">
/// Set when the power has been missing for longer than <see cref="LiveValue.GetLoadTimeout"/>. The load then must not count as ready, because the allocation
/// keeps its last draw without a time limit.
/// </param>
internal sealed record LoadPowerReading(decimal? Power, decimal CountedPower, DateTimeOffset? ReadAt, DateTimeOffset? SettlingUntil, MissingInput? Missing)
{
    /// <summary>
    /// Whether the load is in mode Optimize and the last command gave it a power, so that it runs on what the grid meter says.
    /// </summary>
    public bool RunsOnSurplus { get; init; }
}
