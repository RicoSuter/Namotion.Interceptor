namespace HomeBlaze.Energy.Simulation.Recording.Steps;

/// <summary>
/// The recorded average values of one step of a <see cref="HouseTimeline"/>.
/// </summary>
/// <param name="GridPower">Power in W from the grid, positive when importing.</param>
/// <param name="PvPower">Power in W that the PV produced, not below 0.</param>
/// <param name="BatteryPower">Power in W from all batteries, positive when discharging, 0 without a battery.</param>
/// <param name="BatteryLevel">Level from 0 to 1 of all batteries, weighted by their capacity, 0 without a battery.</param>
/// <param name="BaseLoad">Power in W that the house consumed without the chargers, not below 0. Includes what the inverter draws without sun.</param>
internal readonly record struct RecordedStep(decimal GridPower, decimal PvPower, decimal BatteryPower, decimal BatteryLevel, decimal BaseLoad);
