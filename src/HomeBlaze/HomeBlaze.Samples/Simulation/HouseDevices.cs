using HomeBlaze.Samples.Charging;

namespace HomeBlaze.Samples.Simulation;

/// <summary>
/// The devices that show the state of a simulated house.
/// </summary>
/// <param name="GridMeter">The meter at the connection to the grid.</param>
/// <param name="ProductionMeter">The meter of the PV.</param>
/// <param name="HouseholdMeter">The meter of what the house needs without its cars.</param>
/// <param name="Battery">The battery.</param>
/// <param name="Chargers">The chargers by name.</param>
internal sealed record HouseDevices(
    SimulatedPowerMeter GridMeter,
    SimulatedPowerMeter ProductionMeter,
    SimulatedPowerMeter HouseholdMeter,
    SimulatedBattery Battery,
    IReadOnlyDictionary<string, SimulatedCharger> Chargers)
{
    /// <summary>
    /// Creates new devices of the same kinds.
    /// </summary>
    public HouseDevices CreateCounterparts() => new(
        new SimulatedPowerMeter(GridMeter.Title),
        new SimulatedPowerMeter(ProductionMeter.Title),
        new SimulatedPowerMeter(HouseholdMeter.Title),
        new SimulatedBattery(),
        Chargers.Keys.ToDictionary(name => name, _ => new SimulatedCharger()));

    /// <summary>
    /// Shows a state.
    /// </summary>
    /// <param name="options">The properties of the house.</param>
    /// <param name="state">The state.</param>
    /// <param name="flows">The powers in this state.</param>
    /// <param name="getClockTime">Gets the time of the clock at a time in the house.</param>
    public void Apply(HouseOptions options, HouseState state, HouseFlows flows, Func<DateTimeOffset, DateTimeOffset> getClockTime)
    {
        GridMeter.Apply(flows.GridPower, state.ImportedEnergy, state.ExportedEnergy);
        ProductionMeter.Apply(flows.PvPower, state.ProducedEnergy, null);
        HouseholdMeter.Apply(flows.HouseholdPower, state.HouseholdEnergy, null);
        Battery.BatteryLevel = options.Battery is null ? null : decimal.Round(state.House.BatteryLevel, 3);
        Battery.Power = options.Battery is null ? null : flows.BatteryPower;
        foreach (var charger in options.Chargers)
        {
            var (device, chargerState) = (Chargers[charger.Name], state.Chargers[charger.Name]);
            device.Apply(charger, chargerState, flows.ChargingPowers[charger.Name], getClockTime(state.Time));
            if (chargerState.LastReport is { } report)
            {
                device.Car.Apply(charger, report, getClockTime(report.MeasuredAt));
            }
        }
    }
}
