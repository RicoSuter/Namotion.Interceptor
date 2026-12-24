namespace HomeBlaze.Energy.Simulation.House;

/// <summary>
/// The average power flows of one step of a <see cref="VirtualHouse"/>. They balance: <c>PvPower + GridPower + BatteryPower = LoadPower</c>.
/// </summary>
/// <param name="GridPower">Power in W from the grid, positive when importing.</param>
/// <param name="BatteryPower">Power in W from the battery, positive when discharging.</param>
/// <param name="BatteryLevel">Battery level from 0 to 1 after the step, 0 without a battery.</param>
/// <param name="PvPower">Power in W that the PV produces.</param>
/// <param name="LoadPower">Power in W that the house consumes, the base load and all loads together.</param>
public readonly record struct HouseStep(decimal GridPower, decimal BatteryPower, decimal BatteryLevel, decimal PvPower, decimal LoadPower);
