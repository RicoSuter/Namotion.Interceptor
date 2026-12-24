using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Loads;

namespace HomeBlaze.Energy.Blazor.Decisions;

/// <summary>Keeps the shown reason of a charging car steady, because in unsteady sun the stop delay begins and ends nearly every minute.</summary>
internal static class SteadyReason
{
    private static readonly TimeSpan MinimumDuration = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Whether a load would stop, but for less than a minute so far, which is too short to announce it.
    /// </summary>
    /// <param name="reason">The reason of the simulation.</param>
    /// <param name="time">The time of the reason.</param>
    /// <param name="stopDelay">The delay after which the load would stop.</param>
    public static bool IsShortDeficit(LoadReason reason, DateTimeOffset time, TimeSpan stopDelay) =>
        reason is { Kind: LoadReasonKind.StoppingSoon, Until: { } until } && time - (until - stopDelay) < MinimumDuration;

    /// <summary>Gets the stop delay of a load of an energy manager.</summary>
    public static TimeSpan GetStopDelay(EnergyManager manager, FlexibleLoadAdapter load) =>
        load.Timing?.StopDelay ?? manager.Timing.StopDelay ?? TimingConfiguration.DefaultStopDelay;
}
