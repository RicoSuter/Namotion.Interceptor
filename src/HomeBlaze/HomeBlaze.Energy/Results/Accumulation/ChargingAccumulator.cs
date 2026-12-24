using HomeBlaze.Energy.Simulation.House;
using HomeBlaze.Energy.Simulation.Vehicles;

namespace HomeBlaze.Energy.Results.Accumulation;

/// <summary>
/// Sums up what a car got in a session.
/// </summary>
internal sealed class ChargingAccumulator
{
    private DateTimeOffset? _startedAt;
    private DateTimeOffset? _endedAt;
    private decimal _energyFromPv;
    private decimal _energyFromBattery;
    private decimal _energyFromGrid;
    private decimal _costFromPv;
    private decimal _costFromGrid;

    /// <summary>
    /// Energy in Wh that the car did not get.
    /// </summary>
    public decimal MissingEnergy { get; set; }

    public void Add(in LoadStep step)
    {
        _energyFromPv += step.Energy.FromPv;
        _energyFromBattery += step.Energy.FromBattery;
        _energyFromGrid += step.Energy.FromGrid;
        _costFromPv += step.PvCost;
        _costFromGrid += step.GridCost;
        if (step.IsCharging)
        {
            _startedAt ??= step.Start;
            _endedAt = step.Start + step.Duration;
        }
    }

    /// <param name="averageImportPrice">The price per kWh that the energy from the battery is valued with.</param>
    /// <param name="openUntil">The end of the simulated time when the car is still plugged in then, otherwise null.</param>
    /// <param name="vehicle">The car, or null when the level is not used for the load.</param>
    public SessionCharging CreateResult(decimal averageImportPrice, DateTimeOffset? openUntil, PluggedInVehicle? vehicle) => new(
        _startedAt,
        _endedAt == openUntil ? null : _endedAt,
        new EnergySplit(_energyFromPv, _energyFromBattery, _energyFromGrid),
        new EnergyCost(_costFromPv, EnergyCost.Calculate(_energyFromBattery, averageImportPrice), _costFromGrid),
        MissingEnergy)
    {
        Level = GetLevel(vehicle)
    };

    /// <summary>
    /// Gets the charge level from 0 to 1 of a car that has got this energy, or null when it is not known.
    /// </summary>
    /// <param name="vehicle">The car, or null when the level is not used for the load.</param>
    public decimal? GetLevel(PluggedInVehicle? vehicle) =>
        // A rounding error of the energy is not below the minimum level.
        vehicle?.GetLevel(Math.Max(0m, _energyFromPv + _energyFromBattery + _energyFromGrid)) is { } level ? decimal.Round(level, 9) : null;
}
