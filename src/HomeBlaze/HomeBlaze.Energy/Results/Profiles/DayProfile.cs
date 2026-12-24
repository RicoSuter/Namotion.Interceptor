using System.Collections.Immutable;

namespace HomeBlaze.Energy.Results.Profiles;

/// <summary>
/// The course of a local day. All values are averages over intervals of <see cref="Interval"/>, and the interval with the index i starts i
/// intervals after <paramref name="Start"/>. They end with the simulated time. An interval without covered time is <see cref="float.NaN"/>,
/// in one that is covered in part only this part counts.
/// </summary>
/// <param name="Date">The day.</param>
/// <param name="Start">Start of the first interval, which is the start of the day unless the simulation starts during it.</param>
/// <param name="PvPower">Power in W that the PV produces, the same in all variants.</param>
/// <param name="BaseLoad">Power in W that the house consumes without the loads, the same in all variants.</param>
/// <param name="Real">What really happened.</param>
/// <param name="WithoutManager">The simulation in which every car charges at once. It answers what would have been while the manager was really active.</param>
/// <param name="WithManager">The simulation with the energy manager.</param>
public sealed record DayProfile(
    DateOnly Date,
    DateTimeOffset Start,
    ImmutableArray<float> PvPower,
    ImmutableArray<float> BaseLoad,
    VariantProfile Real,
    VariantProfile WithoutManager,
    VariantProfile WithManager)
{
    /// <summary>
    /// The length of an interval.
    /// </summary>
    public static TimeSpan Interval { get; } = TimeSpan.FromMinutes(5);
}
