namespace HomeBlaze.Energy.Results;

/// <summary>
/// What the energy of a load costs by source, in the currency of the tariff and not rounded.
/// </summary>
/// <param name="FromPv">What the energy from the PV would have earned in the grid.</param>
/// <param name="FromBattery">The energy from the battery at <see cref="SimulationComparison.AverageImportPrice"/>.</param>
/// <param name="FromGrid">The energy from the grid at the import price at the time.</param>
public readonly record struct EnergyCost(decimal FromPv, decimal FromBattery, decimal FromGrid)
{
    internal const decimal WattHoursPerKilowattHour = 1000m;

    /// <summary>
    /// The cost of the energy from all sources.
    /// </summary>
    public decimal Total => FromPv + FromBattery + FromGrid;

    /// <summary>
    /// The cost of an energy in Wh at a price per kWh.
    /// </summary>
    internal static decimal Calculate(decimal energy, decimal price) => energy * price / WattHoursPerKilowattHour;
}
