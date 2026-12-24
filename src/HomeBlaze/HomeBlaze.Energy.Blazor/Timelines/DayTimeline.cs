using System.Collections.Immutable;
using HomeBlaze.Energy.Results;

namespace HomeBlaze.Energy.Blazor.Timelines;

/// <summary>
/// What the cars did on a day, without and with the energy manager.
/// </summary>
/// <param name="From">The start of the day, or of the simulated time when it starts during the day.</param>
/// <param name="To">The end of the day, or of the simulated time when it ends during the day.</param>
/// <param name="LoadIds">The chargers that had a car on this day, in the order of the configuration.</param>
/// <param name="ShownLoadIds">Those of them whose cars are in the timelines. At least one, when there is any.</param>
/// <param name="SimulatedFrom">The start of the simulated time.</param>
/// <param name="Sessions">The sessions of the shown cars, in the order of their plug in.</param>
/// <param name="Left">The day without the energy manager, which is real while it did not control the cars.</param>
/// <param name="Right">The day with the energy manager, which is real while it did.</param>
/// <param name="Gaps">The times from half an hour on in which nothing was recorded, which neither column has.</param>
/// <param name="IsRecorded">Whether anything was recorded on this day. Otherwise it is not known whether a car was there.</param>
public sealed record DayTimeline(
    DateTimeOffset From,
    DateTimeOffset To,
    ImmutableArray<string> LoadIds,
    ImmutableArray<string> ShownLoadIds,
    DateTimeOffset SimulatedFrom,
    ImmutableArray<SessionResult> Sessions,
    TimelineColumn Left,
    TimelineColumn Right,
    ImmutableArray<(DateTimeOffset From, DateTimeOffset To)> Gaps,
    bool IsRecorded)
{
    /// <summary>Whether the car of a session was plugged in on this day. One that was there at the start of the simulation came earlier.</summary>
    public bool IsArrival(SessionResult session) => session.PluggedInAt >= From && session.PluggedInAt > SimulatedFrom;
}
