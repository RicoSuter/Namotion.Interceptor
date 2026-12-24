using HomeBlaze.Energy.Simulation.Recording.Sources;
using HomeBlaze.Energy.Tariffs;
using HomeBlaze.History.Abstractions;

namespace HomeBlaze.Energy.Simulation.Setup;

/// <summary>
/// Everything that decides the results of a simulation, apart from the history.
/// </summary>
/// <param name="Start">Start of the simulated time.</param>
/// <param name="Sources">Where the recorded values are.</param>
/// <param name="Options">The simulated house, with the loads in the order of the chargers of the sources.</param>
/// <param name="Tariff">What the tariff of the options was created from.</param>
internal sealed record SimulationSetup(DateTimeOffset Start, RecordedSources Sources, SimulationOptions Options, TariffDefinition Tariff)
{
    // The day before has no start in UTC in the time zones east of it, and nothing was recorded in this year.
    private static readonly DateOnly FirstDay = DateOnly.MinValue.AddDays(1);

    /// <summary>
    /// The longest time after which a change at a charger is recorded.
    /// </summary>
    public TimeSpan LongestReportingDelay => Sources.Chargers.Select(charger => charger.ReportingDelay).DefaultIfEmpty().Max();

    /// <summary>
    /// Gets the start of a local day.
    /// </summary>
    /// <param name="date">The day, or null for the one 30 days ago.</param>
    /// <param name="now">The current time.</param>
    /// <param name="timeZone">The time zone of the day.</param>
    public static DateTimeOffset GetStart(DateOnly? date, DateTimeOffset now, TimeZoneInfo timeZone)
    {
        date ??= DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, timeZone).DateTime).AddDays(-EnergyManager.DefaultSimulatedDays);
        return BucketAlignment.LocalTimeToInstant((date > FirstDay ? date.Value : FirstDay).ToDateTime(TimeOnly.MinValue), timeZone);
    }

    /// <summary>
    /// Whether another setup gives the same results, so that a simulation can continue with it.
    /// </summary>
    public bool IsSameAs(SimulationSetup other) =>
        Start == other.Start && IsSame(Sources, other.Sources)
        && IsSame(Options, other.Options)
        && IsSame(Tariff, other.Tariff);

    // Without the cars, which the loads of the options have as well.
    private static bool IsSame(RecordedSources first, RecordedSources second) =>
        HasSameMeters(first, second)
        && first.Batteries.SequenceEqual(second.Batteries)
        && first.Chargers.SequenceEqual(second.Chargers)
        && first.OtherManagers.SequenceEqual(second.OtherManagers);

    private static bool IsSame(SimulationOptions first, SimulationOptions second) =>
        (first.Site, first.Battery, first.TimeZone).Equals((second.Site, second.Battery, second.TimeZone))
        && first.Loads.SequenceEqual(second.Loads)
        && first.Circuits.SequenceEqual(second.Circuits);

    private static bool IsSame(TariffDefinition first, TariffDefinition second) =>
        (first.DefaultImportPrice, first.DefaultExportPrice) == (second.DefaultImportPrice, second.DefaultExportPrice)
        && first.Windows.SequenceEqual(second.Windows)
        && first.Holidays.SequenceEqual(second.Holidays)
        && HasSamePeriods(first, second);

    private static bool IsSame(TariffPeriod first, TariffPeriod second) =>
        first with { Windows = [] } == second with { Windows = [] } && first.Windows.SequenceEqual(second.Windows);

    private static bool HasSamePeriods(TariffDefinition first, TariffDefinition second) =>
        first.Periods.Length == second.Periods.Length
        && first.Periods.Zip(second.Periods).All(periods => IsSame(periods.First, periods.Second));

    private static bool HasSameMeters(RecordedSources first, RecordedSources second) =>
        (first.ProductionIncludesBattery, first.IsControllingPath) == (second.ProductionIncludesBattery, second.IsControllingPath)
        && first.Grid.SequenceEqual(second.Grid)
        && first.Production.SequenceEqual(second.Production);
}
