using HomeBlaze.Energy.Results;
using HomeBlaze.Energy.Results.Profiles;

namespace HomeBlaze.Energy.Blazor.Timelines;

/// <summary>
/// Where a part of a timeline comes from. While the energy manager really controls the cars, the real values are those with it.
/// </summary>
/// <param name="IsReal">Whether it really happened.</param>
/// <param name="GetVariant">Gets its course of a day.</param>
/// <param name="GetCharging">Gets its charging of a session.</param>
public sealed record TimelineSource(bool IsReal, Func<DayProfile, VariantProfile> GetVariant, Func<SessionResult, SessionCharging> GetCharging)
{
    /// <summary>The recorded day.</summary>
    public static TimelineSource Real { get; } = new(IsReal: true, day => day.Real, session => session.Real);

    /// <summary>The simulated day on which every car charges at once.</summary>
    public static TimelineSource WithoutManager { get; } = new(IsReal: false, day => day.WithoutManager, session => session.WithoutManager);

    /// <summary>The simulated day with the energy manager.</summary>
    public static TimelineSource WithManager { get; } = new(IsReal: false, day => day.WithManager, session => session.WithManager);
}
