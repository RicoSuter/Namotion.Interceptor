using System.Collections.Immutable;

namespace HomeBlaze.Energy.Results.Profiles;

/// <summary>
/// What a <see cref="ProfileRecorder"/> needs to continue at a point in time.
/// </summary>
/// <param name="Finished">The profiles of the days before.</param>
/// <param name="Current">The day that goes on, null before the first step. It must not be changed, only clones of it.</param>
internal sealed record ProfileState(ImmutableArray<DayProfile> Finished, DayProfileAccumulator? Current)
{
    /// <summary>
    /// The state at the start of a simulation.
    /// </summary>
    public static ProfileState Empty { get; } = new([], null);
}
