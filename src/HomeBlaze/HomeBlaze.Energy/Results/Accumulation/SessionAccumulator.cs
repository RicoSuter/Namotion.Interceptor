using HomeBlaze.Energy.Simulation.Recording;
using HomeBlaze.Energy.Simulation.Vehicles;

namespace HomeBlaze.Energy.Results.Accumulation;

/// <summary>
/// Sums up a session in every variant.
/// </summary>
internal sealed class SessionAccumulator(ChargingSession session)
{
    private readonly ChargingAccumulator[] _variants = [new(), new(), new()];

    public ChargingSession Session { get; } = session;

    /// <summary>
    /// The car, or null when the level is not used for the load. Set when the simulated cars arrive.
    /// </summary>
    public PluggedInVehicle? Vehicle { get; set; }

    public ChargingAccumulator this[SimulationVariant variant] => _variants[(int)variant];

    /// <summary>
    /// The covered time in which the car was plugged in and this or another energy manager controlled the charger.
    /// </summary>
    public ManagerTime ManagerTime { get; } = new();

    /// <summary>
    /// Gets the charge level of the car from 0 to 1 with the energy until now, or null when it is not known.
    /// </summary>
    public decimal? GetLevel(SimulationVariant variant) => this[variant].GetLevel(Vehicle);

    /// <inheritdoc cref="ChargingAccumulator.CreateResult"/>
    /// <param name="averageImportPrice">The price per kWh that the energy from the battery is valued with.</param>
    /// <param name="end">The end of the simulated time.</param>
    public SessionResult CreateResult(decimal averageImportPrice, DateTimeOffset end)
    {
        DateTimeOffset? openUntil = Session.UnpluggedAt is null ? end : null;
        return new SessionResult(
            Session.LoadId,
            Session.PluggedInAt,
            Session.UnpluggedAt,
            Session.CoveredShare,
            this[SimulationVariant.Real].CreateResult(averageImportPrice, openUntil, Vehicle),
            this[SimulationVariant.WithoutManager].CreateResult(averageImportPrice, openUntil, Vehicle),
            this[SimulationVariant.WithManager].CreateResult(averageImportPrice, openUntil, Vehicle))
        {
            ActiveShare = ManagerTime.ActiveShare,
            OtherActiveShare = ManagerTime.OtherActiveShare,
            Vehicle = Vehicle is null ? null : new SessionVehicle(Vehicle.Vehicle?.Vehicle.Name, Vehicle.LevelAtPlugIn, Vehicle.Vehicle?.MinimumLevel)
            {
                IsReallyBelowLimit = Vehicle.IsReallyBelowLimit
            }
        };
    }
}
