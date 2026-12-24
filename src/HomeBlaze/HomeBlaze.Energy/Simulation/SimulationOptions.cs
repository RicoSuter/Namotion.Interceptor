using System.Collections.Immutable;
using System.Globalization;
using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Simulation.House;
using HomeBlaze.Energy.Surplus;
using HomeBlaze.Energy.Tariffs;

namespace HomeBlaze.Energy.Simulation;

/// <summary>
/// The house that a <see cref="SimulationEngine"/> simulates. A missing site, tariff or time zone, and a buffer level of the site that is switched on
/// but not above the reserve of the battery, throw an <see cref="ArgumentException"/>.
/// </summary>
/// <param name="Site">How the simulated manager uses the battery and the surplus.</param>
/// <param name="Battery">The battery, all batteries of the house together, or null without one.</param>
/// <param name="Loads">The loads, in the order of the chargers in the recorded sources. A default array counts as empty.</param>
/// <param name="Circuits">
/// The circuits of the loads. Without a manager their limits apply as well, whoever keeps them, because a car cannot charge with more.
/// Their <see cref="CircuitInput.UnmanagedPower"/> applies all the time. A default array counts as empty.
/// </param>
/// <param name="Tariff">The prices.</param>
/// <param name="TimeZone">Decides where a day of the results begins.</param>
internal sealed record SimulationOptions(
    SiteOptions Site,
    BatteryOptions? Battery,
    ImmutableArray<SimulatedLoad> Loads,
    ImmutableArray<CircuitInput> Circuits,
    Tariff Tariff,
    TimeZoneInfo TimeZone)
{
    /// <summary>
    /// How the simulated manager uses the battery and the surplus.
    /// </summary>
    public SiteOptions Site { get; } = Validate(Site, Battery);

    /// <summary>
    /// The battery, or null without one.
    /// </summary>
    public BatteryOptions? Battery { get; } = Battery;

    /// <summary>
    /// The prices.
    /// </summary>
    public Tariff Tariff { get; init => field = value ?? throw new ArgumentNullException(nameof(Tariff)); } =
        Tariff ?? throw new ArgumentNullException(nameof(Tariff));

    /// <summary>
    /// Decides where a day of the results begins.
    /// </summary>
    public TimeZoneInfo TimeZone { get; init => field = value ?? throw new ArgumentNullException(nameof(TimeZone)); } =
        TimeZone ?? throw new ArgumentNullException(nameof(TimeZone));

    /// <summary>
    /// The day of the results that a point in time belongs to.
    /// </summary>
    internal DateOnly GetLocalDate(DateTimeOffset time) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time, TimeZone).DateTime);

    private static SiteOptions Validate(SiteOptions site, BatteryOptions? battery)
    {
        ArgumentNullException.ThrowIfNull(site);
        if (battery is not null)
        {
            ThrowIfNotAboveReserve(site.BufferLevel, battery.ReserveLevel, nameof(SiteOptions.BufferLevel));
            ThrowIfNotAboveReserve(site.BufferStartLevel, battery.ReserveLevel, nameof(SiteOptions.BufferStartLevel));
        }

        return site;
    }

    // 1 switches the level off. At its reserve the battery gives nothing, so what should run from the battery would run from the grid.
    private static void ThrowIfNotAboveReserve(decimal level, decimal reserveLevel, string name)
    {
        if (level < 1m && level <= reserveLevel)
        {
            throw new ArgumentException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The {name} {level} must be above the reserve level {reserveLevel} of the battery, or 1 to switch it off."),
                nameof(Site));
        }
    }
}
