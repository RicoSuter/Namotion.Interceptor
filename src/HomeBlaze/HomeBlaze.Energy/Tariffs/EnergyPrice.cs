namespace HomeBlaze.Energy.Tariffs;

/// <summary>
/// The price of one kWh at a point in time, in the currency of the tariff.
/// </summary>
/// <param name="Import">What one kWh from the grid costs.</param>
/// <param name="Export">What one receives for one kWh into the grid when positive, and pays for it when negative.</param>
internal readonly record struct EnergyPrice(decimal Import, decimal Export);
