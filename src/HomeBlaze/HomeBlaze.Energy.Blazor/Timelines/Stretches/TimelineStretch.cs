using System.Collections.Immutable;
using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Results;
using HomeBlaze.Energy.Results.Profiles;
using HomeBlaze.Energy.Simulation.House;

namespace HomeBlaze.Energy.Blazor.Timelines.Stretches;

/// <summary>
/// A time of a day in which a car does the same for an owner, such as following the sun with a changing power.
/// </summary>
/// <param name="LoadId">The identifier of the charger.</param>
/// <param name="Session">The session of the car, null for power that was recorded without one.</param>
/// <param name="Source">Where it comes from.</param>
/// <param name="Kind">What the car does.</param>
/// <param name="Periods">The recorded or simulated periods without a gap between them, at least one. While charging also the short pauses.</param>
/// <param name="BeganBefore">Whether the car already did the same at the end of the day before.</param>
/// <param name="BeganBeforeSimulation">Whether it is not known since when, because the car was already there at the start of the simulation.</param>
/// <param name="ContinuesAfter">Whether the car still does the same at the start of the next day.</param>
/// <param name="IsOngoing">Whether the car still does the same at the end of the simulated time.</param>
public sealed record TimelineStretch(
    string LoadId,
    SessionResult? Session,
    TimelineSource Source,
    StretchKind Kind,
    ImmutableArray<LoadPeriod> Periods,
    bool BeganBefore,
    bool BeganBeforeSimulation,
    bool ContinuesAfter,
    bool IsOngoing)
{
    /// <summary>The start on this day.</summary>
    public DateTimeOffset From => Periods[0].From;

    /// <summary>The end on this day.</summary>
    public DateTimeOffset To => Periods[^1].To;

    /// <summary>The energy by source on this day.</summary>
    public EnergySplit Energy { get; } = SumEnergy(Periods);

    /// <summary>The lowest power in W while the car charges, or while it waits when it does not charge.</summary>
    public decimal MinimumPower => MainPeriods.Min(period => period.MinimumPower);

    /// <summary>The highest power in W.</summary>
    public decimal MaximumPower => MainPeriods.Max(period => period.MaximumPower);

    /// <summary>The time without the pauses.</summary>
    public TimeSpan ChargingTime => new(Periods.Where(period => period.IsCharging).Sum(period => (period.To - period.From).Ticks));

    /// <summary>The average power in W while the car charges.</summary>
    public decimal AveragePower => ChargingTime > TimeSpan.Zero ? Energy.Total * TimeSpan.TicksPerHour / ChargingTime.Ticks : 0m;

    /// <summary>The source of the largest part of the energy.</summary>
    public EnergySource MainSource => Energy switch
    {
        var (sun, battery, grid) when sun >= battery && sun >= grid => EnergySource.Sun,
        var (_, battery, grid) when battery >= grid => EnergySource.Battery,
        _ => EnergySource.Grid
    };

    /// <summary>How often the car paused in between.</summary>
    public int PauseCount => Kind == StretchKind.Charging
        ? Periods.Zip(Periods.Skip(1)).Count(pair => pair.First.IsCharging && !pair.Second.IsCharging)
        : 0;

    /// <summary>The reason that the energy manager had for the longest time, null when it never had one.</summary>
    public LoadReasonKind? MainReason => MainPeriods
        .Where(period => period.Reason is not null)
        .GroupBy(period => period.Reason)
        .MaxBy(Sum)?
        .Key;

    /// <summary>Whether <see cref="MainReason"/> applied for at least half of the time.</summary>
    public bool IsMainReasonMostly =>
        2 * Sum(MainPeriods.Where(period => period.Reason == MainReason)) >= Sum(MainPeriods);

    /// <summary>Whether the energy manager also had other reasons.</summary>
    public bool HasOtherReasons => MainPeriods.Select(period => period.Reason).Distinct().Skip(1).Any();

    private IEnumerable<LoadPeriod> MainPeriods => Kind == StretchKind.Charging ? Periods.Where(period => period.IsCharging) : Periods;

    /// <summary>Gets the cost of the energy on this day.</summary>
    /// <param name="averageImportPrice">The price of the energy from the house battery.</param>
    public decimal GetCost(decimal averageImportPrice) => Periods.Sum(period => period.GetCost(averageImportPrice).Total);

    private static long Sum(IEnumerable<LoadPeriod> periods) => periods.Sum(period => (period.To - period.From).Ticks);

    private static EnergySplit SumEnergy(ImmutableArray<LoadPeriod> periods) => new(
        periods.Sum(period => period.Energy.FromPv),
        periods.Sum(period => period.Energy.FromBattery),
        periods.Sum(period => period.Energy.FromGrid));
}
