using System.Collections.Immutable;
using HomeBlaze.Energy.Blazor.Texts;
using HomeBlaze.Energy.Blazor.Timelines.Stretches;
using HomeBlaze.Energy.Simulation.House;

namespace HomeBlaze.Energy.Blazor.Timelines;

/// <summary>
/// One of the two courses of a day.
/// </summary>
/// <param name="Title">What it shows.</param>
/// <param name="BeginsReal">Whether it really happened at the start of the day. Every one of the <paramref name="Switches"/> changes it.</param>
/// <param name="Switches">When the energy manager was switched on or off on this day.</param>
/// <param name="Stretches">The stretches of all cars in the order of their start, as fine as <see cref="StretchDetail.Timeline"/>.</param>
/// <param name="Parts">The same time as fine as <see cref="StretchDetail.Parts"/>.</param>
/// <param name="Energy">The energy of the cars on this day.</param>
/// <param name="Cost">What this energy costs.</param>
/// <param name="MissingEnergy">The energy in Wh that the cars that left on this day lack, so that a low cost is not taken for a saving.</param>
public sealed record TimelineColumn(
    string Title,
    bool BeginsReal,
    ImmutableArray<ManagerSwitch> Switches,
    ImmutableArray<TimelineStretch> Stretches,
    ImmutableArray<TimelineStretch> Parts,
    EnergySplit Energy,
    decimal Cost,
    decimal MissingEnergy)
{
    /// <summary>Whether all of it really happened.</summary>
    public bool IsReal => BeginsReal && Switches.IsEmpty;

    /// <summary>The share from 0 to 1 of the energy that comes from the sun, null when the cars got nearly none.</summary>
    public decimal? SunShare => Energy.Total >= EnergyFormat.SmallestEnergy ? Energy.FromPv / Energy.Total : null;
}
